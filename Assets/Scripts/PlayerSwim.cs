using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 島から島へ「泳ぐ」ためのプレイヤーコントローラ。
/// 水面ではブイヤンシー(浮力)で浮きながら泳ぎ、島の上では歩く。
/// Netcode 上で動作し、操作は所有者(IsOwner)のみが行う。
/// ソロ時はホストが全プレイヤーの所有者になるのでそのまま動く。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class PlayerSwim : NetworkBehaviour
{
    [Header("移動")]
    public float swimSpeed = 5f;
    public float walkSpeed = 4.5f;
    public float acceleration = 12f;
    public float turnSpeed = 12f;
    public float jumpForce = 5.5f;

    [Header("浮力 (水面 y=waterLevel)")]
    public float waterLevel = 0f;
    public float buoyancy = 18f;      // 押し上げの強さ
    public float verticalDamp = 4f;   // 上下の揺れを抑える
    public float diveSpeed = 3f;      // Ctrl で潜る / Space で浮上

    [Header("接地判定")]
    public float groundCheckDist = 0.35f;
    public LayerMask groundMask = ~0;

    [Header("見た目")]
    [Tooltip("顔(頭)の位置。水面より上かどうかの判定に使う。未設定ならカプセル上端で代用。")]
    public Transform facePoint;

    [Header("スタミナ")]
    public float maxStamina = 100f;
    public float swimDrain = 7f;        // 泳ぎ中の消費/秒
    public float sprintDrain = 16f;     // スプリント時の消費/秒
    public float treadDrain = 3f;       // 水中静止(立ち泳ぎ)の消費/秒
    public float recoverRate = 30f;     // 陸上での回復/秒
    public float sprintMultiplier = 1.6f;   // スプリント時の速度倍率
    public float graceTime = 2f;            // スタミナ0後、通常どおり動ける猶予(隠れスタミナ)

    Rigidbody rb;
    Transform camT;
    float capsuleHalf = 1f;
    bool grounded;
    bool inWater;
    bool jumpQueued;
    float stamina;
    float graceTimer;
    Vector3 respawnPoint;

    /// <summary>スタミナ割合 0..1(HUD 表示用)。</summary>
    public float Stamina01 => maxStamina > 0f ? stamina / maxStamina : 0f;
    /// <summary>隠れスタミナ(猶予)中か。</summary>
    public bool InGrace => graceTimer > 0f;
    /// <summary>猶予の経過割合 0..1(1 でリスポーン)。</summary>
    public float Grace01 => graceTime > 0f ? Mathf.Clamp01(graceTimer / graceTime) : 1f;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

        var cap = GetComponent<CapsuleCollider>();
        if (cap != null) capsuleHalf = cap.height * 0.5f;

        stamina = maxStamina;
    }

    public override void OnNetworkSpawn()
    {
        if (IsOwner)
        {
            // プレイヤーごとに別位置へ配置(原点での重なりを防ぐ)。
            // スタート島(z=-10)の南側の浅瀬に横並びでスポーン → 泳いで/歩いて上陸できる。
            Vector3 spawn = new Vector3((OwnerClientId % 4) * 2.5f - 1.25f, 1.5f, -26f);
            transform.position = spawn;
            rb.position = spawn;
            respawnPoint = spawn;

            AcquireCamera();
        }
        else
        {
            // 非所有者はネットワーク同期に任せ、物理は止める
            rb.isKinematic = true;
        }

        Debug.Log($"[NetLog] MyId={NetworkManager.Singleton.LocalClientId} Server={IsServer} Host={IsHost} Client={IsClient} | player owner={OwnerClientId} IsOwner={IsOwner} IsLocalPlayer={IsLocalPlayer} pos={transform.position}");
    }

    void AcquireCamera()
    {
        // 移動をカメラ相対にするための参照(追従対象の設定は CameraFollow 側が行う)
        var cam = Camera.main;
        if (cam != null) camT = cam.transform;
    }

    void Update()
    {
        if (!IsOwner) return;
        if (camT == null) AcquireCamera(); // タイミングでカメラ取得に失敗した場合の再取得
        if (grounded && Input.GetButtonDown("Jump"))
            jumpQueued = true;
    }

    void FixedUpdate()
    {
        if (!IsOwner || rb.isKinematic) return;

        float dt = Time.fixedDeltaTime;

        // 真下の地形を長いレイで探査(接地・法線・水域判定をまとめて行う)
        bool hitGround = Physics.Raycast(transform.position, Vector3.down, out RaycastHit hit,
            60f, groundMask, QueryTriggerInteraction.Ignore);
        grounded = hitGround && (transform.position.y - hit.point.y) <= capsuleHalf + groundCheckDist;
        Vector3 groundNormal = grounded ? hit.normal : Vector3.up;

        // 水域か(真下の地形が水面より下 / 地形が無い)
        bool overWater = !hitGround || hit.point.y < waterLevel - 0.1f;
        // 顔(頭)が水面より上か。FacePoint があればその高さ、無ければカプセル上端で代用。
        float faceY = facePoint != null ? facePoint.position.y : transform.position.y + capsuleHalf;
        bool headAboveWater = faceY > waterLevel;
        // 地上/浅瀬扱い = 足がつく かつ 顔(頭)が水面上。
        // → 頭が水没する深さなら足がついても泳ぎ。深場は浮力で顔が出ても足がつかず泳ぎのまま。
        bool onLand = grounded && headAboveWater;
        inWater = !onLand && overWater;

        // --- 入力(カメラ相対・水平) ---
        Vector3 input = new Vector3(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));
        Vector3 dir = Vector3.zero;
        if (input.sqrMagnitude > 0.01f)
        {
            Vector3 fwd = camT != null ? camT.forward : Vector3.forward;
            Vector3 right = camT != null ? camT.right : Vector3.right;
            fwd.y = 0f; right.y = 0f;
            dir = (fwd.normalized * input.z + right.normalized * input.x).normalized;
        }

        // --- スタミナ(水中で消費・陸上で回復) ---
        bool moving = dir.sqrMagnitude > 0.01f;
        bool sprinting = inWater && moving && stamina > 0f && Input.GetKey(KeyCode.LeftShift);
        if (inWater)
            stamina -= (moving ? (sprinting ? sprintDrain : swimDrain) : treadDrain) * dt;
        else if (grounded)
            stamina += recoverRate * dt;
        stamina = Mathf.Clamp(stamina, 0f, maxStamina);

        // 最後に立った陸地(水面上の島)をチェックポイントに
        if (grounded && !overWater) respawnPoint = transform.position;

        // スタミナ0後の猶予(隠れスタミナ): graceTime 秒は通常どおり動ける。
        // 猶予中に島へ着けなければ最後の島へリスポーン。
        if (stamina <= 0f && inWater)
        {
            graceTimer += dt;
            if (graceTimer >= graceTime) { Respawn(); return; }
        }
        else
        {
            graceTimer = 0f;
        }

        Vector3 vel = rb.linearVelocity;

        if (inWater)
        {
            // 泳ぎ: 水平移動＋浮力(スプリント/息切れで速度が変わる)
            float sp = swimSpeed;
            if (sprinting) sp *= sprintMultiplier;

            Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
            horiz = Vector3.MoveTowards(horiz, dir * sp, acceleration * dt);
            vel.x = horiz.x;
            vel.z = horiz.z;

            // 垂直: 実際に水没している間だけ浮力。水面より上では重力で戻す
            // → 浮力と重力で上下動(ボブ)が出る。Space で押し上げても体が水面上に
            //   張り付いてスライドしない。
            if (transform.position.y < waterLevel)
            {
                float submerge = waterLevel - transform.position.y;
                float up = submerge * buoyancy - vel.y * verticalDamp;
                if (Input.GetKey(KeyCode.Space)) up += diveSpeed * 6f;
                if (Input.GetKey(KeyCode.LeftControl)) up -= diveSpeed * 6f;
                vel.y += up * dt;
                rb.useGravity = false;
            }
            else
            {
                rb.useGravity = true;
            }
            jumpQueued = false; // 水中では Space は浮上でありジャンプではない
        }
        else if (grounded)
        {
            // 接地: 地形の法線に沿って移動 → 斜面を歩いて登れる/滑り落ちない
            Vector3 slopeDir = Vector3.ProjectOnPlane(dir, groundNormal).normalized;
            Vector3 target = slopeDir * walkSpeed;
            vel = Vector3.MoveTowards(vel, target, acceleration * dt);
            rb.useGravity = false; // 斜面での滑落防止
            if (jumpQueued)
            {
                vel.y = jumpForce;
                jumpQueued = false;
                rb.useGravity = true;
            }
        }
        else
        {
            // 空中: 水平のみ制御、上下は重力
            Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
            horiz = Vector3.MoveTowards(horiz, dir * walkSpeed, acceleration * dt);
            vel.x = horiz.x;
            vel.z = horiz.z;
            rb.useGravity = true;
        }

        rb.linearVelocity = vel;

        // 進行方向を向く
        if (dir.sqrMagnitude > 0.01f)
        {
            Quaternion target = Quaternion.LookRotation(dir, Vector3.up);
            rb.MoveRotation(Quaternion.Slerp(rb.rotation, target, turnSpeed * Time.fixedDeltaTime));
        }
    }

    void Respawn()
    {
        Vector3 p = respawnPoint + Vector3.up * 0.5f;
        transform.position = p;
        rb.position = p;
        rb.linearVelocity = Vector3.zero;
        stamina = maxStamina;
        graceTimer = 0f;
    }
}
