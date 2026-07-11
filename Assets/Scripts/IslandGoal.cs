using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 目的の島に置くトリガー。プレイヤーが入るとサーバーへ到達を通知する。
/// </summary>
[RequireComponent(typeof(Collider))]
public class IslandGoal : MonoBehaviour
{
    void Reset()
    {
        GetComponent<Collider>().isTrigger = true;
    }

    void OnTriggerEnter(Collider other)
    {
        var player = other.GetComponentInParent<PlayerSwim>();
        if (player == null) return;

        var netObj = player.GetComponent<NetworkObject>();
        if (netObj == null) return;

        // サーバー(ホスト)側でのみ確定判定
        if (GameManager.Instance != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer)
            GameManager.Instance.ReportArrival(netObj.OwnerClientId);
    }
}
