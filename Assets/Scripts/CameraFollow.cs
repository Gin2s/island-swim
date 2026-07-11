using UnityEngine;

/// <summary>
/// マウスで見回せる三人称追従カメラ。
/// ターゲット(ローカルプレイヤー)は OnNetworkSpawn 時に SetTarget で渡される。
/// </summary>
public class CameraFollow : MonoBehaviour
{
    public Transform target;

    [Header("追従")]
    public float distance = 6f;
    public float height = 2.5f;
    public float followLerp = 12f;

    [Header("マウス感度")]
    public float sensX = 3f;
    public float sensY = 2f;
    public float minPitch = -30f;
    public float maxPitch = 70f;

    float yaw;
    float pitch = 15f;

    public void SetTarget(Transform t)
    {
        target = t;
        if (t != null) yaw = t.eulerAngles.y;
    }

    void LateUpdate()
    {
        if (target == null) return;

        if (Input.GetMouseButton(1) || Input.GetKey(KeyCode.LeftAlt) == false)
        {
            yaw += Input.GetAxisRaw("Mouse X") * sensX;
            pitch -= Input.GetAxisRaw("Mouse Y") * sensY;
            pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
        }

        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 focus = target.position + Vector3.up * (height * 0.5f);
        Vector3 desired = focus - rot * Vector3.forward * distance + Vector3.up * height;

        transform.position = Vector3.Lerp(transform.position, desired, followLerp * Time.deltaTime);
        transform.LookAt(focus);
    }
}
