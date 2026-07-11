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

    Rigidbody rb;
    Transform camT;
    bool grounded;
    bool inWater;
    bool jumpQueued;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
    }

    public override void OnNetworkSpawn()
    {
        if (IsOwner)
        {
            // プレイヤーごとに別位置へ配置(原点での重なりを防ぐ)。
            // スタート島(z=-12)の手前に横並びでスポーン。
            Vector3 spawn = new Vector3((OwnerClientId % 4) * 2.5f - 1.25f, 1f, -8f);
            transform.position = spawn;
            rb.position = spawn;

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

        // 接地判定
        grounded = Physics.Raycast(transform.position, Vector3.down,
            GetComponent<CapsuleCollider>() != null
                ? GetComponent<CapsuleCollider>().height * 0.5f + groundCheckDist
                : 1f + groundCheckDist,
            groundMask, QueryTriggerInteraction.Ignore);

        // 水中判定(カプセル中心が水面より下)
        inWater = transform.position.y < waterLevel;

        // --- 入力(カメラ相対) ---
        Vector3 input = new Vector3(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));
        Vector3 dir = Vector3.zero;
        if (input.sqrMagnitude > 0.01f)
        {
            Vector3 fwd = camT != null ? camT.forward : Vector3.forward;
            Vector3 right = camT != null ? camT.right : Vector3.right;
            fwd.y = 0f; right.y = 0f;
            dir = (fwd.normalized * input.z + right.normalized * input.x).normalized;
        }

        float speed = inWater ? swimSpeed : walkSpeed;
        Vector3 targetVel = dir * speed;

        // 水平方向の速度を目標へ寄せる
        Vector3 vel = rb.linearVelocity;
        Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
        horiz = Vector3.MoveTowards(horiz, targetVel, acceleration * Time.fixedDeltaTime);
        vel.x = horiz.x;
        vel.z = horiz.z;

        if (inWater)
        {
            // 浮力: 沈むほど強く押し上げ、上下揺れを減衰
            float submerge = waterLevel - transform.position.y;
            float up = submerge * buoyancy - vel.y * verticalDamp;

            // Space で浮上 / Left Ctrl で潜水
            if (Input.GetKey(KeyCode.Space)) up += diveSpeed * 6f;
            if (Input.GetKey(KeyCode.LeftControl)) up -= diveSpeed * 6f;

            vel.y += up * Time.fixedDeltaTime;
            rb.useGravity = false;
        }
        else
        {
            rb.useGravity = true;
            if (jumpQueued)
            {
                vel.y = jumpForce;
                jumpQueued = false;
            }
        }

        rb.linearVelocity = vel;

        // 進行方向を向く
        if (dir.sqrMagnitude > 0.01f)
        {
            Quaternion target = Quaternion.LookRotation(dir, Vector3.up);
            rb.MoveRotation(Quaternion.Slerp(rb.rotation, target, turnSpeed * Time.fixedDeltaTime));
        }
    }
}
