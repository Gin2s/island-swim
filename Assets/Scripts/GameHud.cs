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
    Texture2D bar;

    void OnGUI()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return;

        if (big == null)
            big = new GUIStyle(GUI.skin.label) { fontSize = 28, fontStyle = FontStyle.Bold };
        if (bar == null)
        {
            bar = new Texture2D(1, 1);
            bar.SetPixel(0, 0, Color.white);
            bar.Apply();
        }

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
            DrawStaminaBar(nm);
            GUI.Label(new Rect(12, Screen.height - 60, 700, 50),
                "WASD: 泳ぐ/歩く   Shift: 加速   Space: 浮上/ジャンプ   Ctrl: 潜る   マウス: 視点");
        }
    }

    void DrawStaminaBar(NetworkManager nm)
    {
        // このインスタンスの自分のプレイヤーのスタミナを表示
        var local = nm.LocalClient;
        if (local == null || local.PlayerObject == null) return;
        var player = local.PlayerObject.GetComponent<PlayerSwim>();
        if (player == null) return;

        float w = 300f, h = 18f;
        float x = (Screen.width - w) * 0.5f;
        float y = Screen.height - 88f;

        Color fill = player.Exhausted ? new Color(0.85f, 0.2f, 0.2f)
                   : player.Stamina01 < 0.3f ? new Color(0.9f, 0.6f, 0.15f)
                   : new Color(0.3f, 0.8f, 0.4f);

        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(new Rect(x - 2f, y - 2f, w + 4f, h + 4f), bar);
        GUI.color = fill;
        GUI.DrawTexture(new Rect(x, y, w * Mathf.Clamp01(player.Stamina01), h), bar);
        GUI.color = Color.white;

        GUI.Label(new Rect(x, y - 20f, w, 20f),
            player.Exhausted ? "スタミナ(息切れ!)" : "スタミナ");
    }
}
