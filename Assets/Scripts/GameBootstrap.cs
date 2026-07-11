using Unity.Netcode;
using UnityEngine;

/// <summary>
/// サーバー(ホスト)起動時に GameManager を動的スポーンする。
/// シーン配置の NetworkObject を避けることで、クライアント接続時の
/// シーン同期での展開失敗(NullReferenceException)を回避する。
/// NetworkManager と同じ GameObject に付ける。
/// </summary>
[RequireComponent(typeof(NetworkManager))]
public class GameBootstrap : MonoBehaviour
{
    public GameObject gameManagerPrefab;

    NetworkManager nm;

    void Awake()
    {
        nm = GetComponent<NetworkManager>();
        nm.OnServerStarted += HandleServerStarted;
    }

    void OnDestroy()
    {
        if (nm != null) nm.OnServerStarted -= HandleServerStarted;
    }

    void HandleServerStarted()
    {
        if (gameManagerPrefab == null) return;
        if (GameManager.Instance != null) return; // 二重生成防止

        var go = Instantiate(gameManagerPrefab);
        go.GetComponent<NetworkObject>().Spawn();
    }
}
