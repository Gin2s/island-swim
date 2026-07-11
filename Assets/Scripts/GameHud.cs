using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 接続用の簡易 HUD。未接続なら Host / Client / Server ボタン、
/// 接続中はゴール状態を表示する。プロトタイプの検証用。
/// ソロで遊ぶ場合は「Host」を押すだけ。
/// </summary>
public class GameHud : MonoBehaviour
{
    GUIStyle big;

    void OnGUI()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return;

        if (big == null)
            big = new GUIStyle(GUI.skin.label) { fontSize = 28, fontStyle = FontStyle.Bold };

        GUILayout.BeginArea(new Rect(12, 12, 260, 220));

        if (!nm.IsClient && !nm.IsServer)
        {
            GUILayout.Label("島スイム プロトタイプ", big);
            if (GUILayout.Button("Host (ソロ / ホスト)", GUILayout.Height(40))) nm.StartHost();
            if (GUILayout.Button("Client (参加)", GUILayout.Height(30))) nm.StartClient();
            if (GUILayout.Button("Server (専用)", GUILayout.Height(30))) nm.StartServer();
        }
        else
        {
            GUILayout.Label(nm.IsHost ? "HOST" : nm.IsServer ? "SERVER" : "CLIENT");
            GUILayout.Label($"接続数: {nm.ConnectedClientsList.Count}");
            if (GameManager.Instance != null && GameManager.Instance.GoalReached.Value)
                GUILayout.Label("★ ゴール到達! ★", big);
            if (GUILayout.Button("切断")) nm.Shutdown();
        }

        GUILayout.EndArea();

        if (nm.IsClient || nm.IsServer)
        {
            GUI.Label(new Rect(12, Screen.height - 60, 600, 50),
                "WASD: 泳ぐ/歩く   Space: 浮上/ジャンプ   Ctrl: 潜る   マウス: 視点");
        }
    }
}
