using UnityEngine;

/// <summary>
/// カエルのコードモーション。関節 Transform を sin 波で駆動する純粋な見た目処理。
/// 所有者/非所有者を問わず各クライアントで動くよう、状態は同期済み Transform から
/// ローカルに導出する(位置差分で速度、Y で水没、下向きレイで陸/水)。
/// → NetworkAnimator 不要。ビルダーが各関節参照を代入する。
/// </summary>
public class SwimAnimator : MonoBehaviour
{
    [Header("関節(ビルダーが代入)")]
    public Transform body;       // カエル全体のルート(ボブ/ピッチ用)
    public Transform frontArmL, frontArmR;
    public Transform backLegL, backLegR;

    [Header("パラメータ")]
    public float waterLevel = 0f;
    public float swimKickAmp = 55f;   // 後脚キックの振幅(度)
    public float swimArmAmp = 22f;    // 前腕のかき
    public float idleLegAmp = 10f;    // 水中静止時の脚の揺れ
    public float walkAmp = 28f;       // 陸のワドル
    public float bodyBob = 0.05f;     // 水中の上下ボブ
    public float baseFreq = 0.9f;     // 基本周期(cycle/sec)
    public float speedFreq = 0.18f;   // 速度で周期を速める係数
    public float blendSpeed = 6f;     // 状態ブレンド速度

    Vector3 lastPos;
    float phase;
    float swimW, moveW;               // 泳ぎ/移動のブレンド重み 0..1

    Quaternion body0, armL0, armR0, legL0, legR0;
    Vector3 bodyPos0;

    void Awake()
    {
        var swim = GetComponent<PlayerSwim>();
        if (swim != null) waterLevel = swim.waterLevel;
        lastPos = transform.position;

        if (body) { body0 = body.localRotation; bodyPos0 = body.localPosition; }
        if (frontArmL) armL0 = frontArmL.localRotation;
        if (frontArmR) armR0 = frontArmR.localRotation;
        if (backLegL) legL0 = backLegL.localRotation;
        if (backLegR) legR0 = backLegR.localRotation;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // --- 状態をローカル導出(同期 Transform ベース) ---
        Vector3 pos = transform.position;
        Vector3 d = pos - lastPos;
        lastPos = pos;
        float planarSpeed = new Vector2(d.x, d.z).magnitude / dt;

        bool onLand = false;
        if (Physics.Raycast(pos, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore))
            onLand = hit.point.y > waterLevel - 0.05f && (pos.y - hit.point.y) < 1.2f;

        bool moving = planarSpeed > 0.3f;
        swimW = Mathf.MoveTowards(swimW, onLand ? 0f : 1f, blendSpeed * dt);
        moveW = Mathf.MoveTowards(moveW, moving ? 1f : 0f, blendSpeed * dt);

        // 位相(移動が速いほど速く)
        float freq = baseFreq + speedFreq * Mathf.Min(planarSpeed, 8f);
        phase += freq * dt;
        float w = phase * Mathf.PI * 2f;
        float sinw = Mathf.Sin(w);

        // --- 後脚 ---
        // 泳ぎ: 左右対称の平泳ぎキック(力強い蹴り→戻し を非対称波で)。振幅は移動で増減。
        float kickShaped = Mathf.Sign(sinw) * Mathf.Pow(Mathf.Abs(sinw), 0.6f);
        float legSwim = kickShaped * Mathf.Lerp(idleLegAmp, swimKickAmp, moveW);
        // 陸: 左右交互のワドル
        float legWalk = sinw * walkAmp * moveW;
        float legL = Mathf.Lerp(legWalk, legSwim, swimW);
        float legR = Mathf.Lerp(-legWalk, legSwim, swimW);
        ApplyX(backLegL, legL0, legL);
        ApplyX(backLegR, legR0, legR);

        // --- 前腕 ---
        float armSwim = Mathf.Sin(w + Mathf.PI * 0.5f) * swimArmAmp * Mathf.Lerp(0.4f, 1f, moveW);
        float armWalk = sinw * (walkAmp * 0.5f) * moveW;
        float armL = Mathf.Lerp(armWalk, armSwim, swimW);
        float armR = Mathf.Lerp(-armWalk, armSwim, swimW);
        ApplyX(frontArmL, armL0, armL);
        ApplyX(frontArmR, armR0, armR);

        // --- 体 ---
        if (body)
        {
            float bob = Mathf.Sin(w * 0.5f) * bodyBob * Mathf.Lerp(0.5f, 1f, moveW) * swimW;
            float roll = sinw * 6f * moveW * (1f - swimW); // 陸のワドルで左右に揺れる
            body.localPosition = bodyPos0 + new Vector3(0f, bob, 0f);
            body.localRotation = body0 * Quaternion.Euler(0f, 0f, roll);
        }
    }

    static void ApplyX(Transform t, Quaternion baseRot, float angleX)
    {
        if (t != null) t.localRotation = baseRot * Quaternion.Euler(angleX, 0f, 0f);
    }
}
