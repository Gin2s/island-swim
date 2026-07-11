using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// ゴール(目的の島)到達を管理する。サーバー(ホスト)が判定を持ち、
/// 到達したプレイヤー数を全クライアントへ同期する。
/// プロトタイプでは「1人でも目的の島に着いたらクリア」。
/// </summary>
public class GameManager : NetworkBehaviour
{
    public static GameManager Instance { get; private set; }

    public NetworkVariable<bool> GoalReached = new NetworkVariable<bool>(false);

    readonly HashSet<ulong> arrived = new HashSet<ulong>();

    void Awake()
    {
        Instance = this;
    }

    /// <summary>目的の島のトリガーから呼ばれる(サーバー側で判定)。</summary>
    public void ReportArrival(ulong clientId)
    {
        if (!IsServer) return;
        arrived.Add(clientId);
        GoalReached.Value = true;
        Debug.Log($"[GameManager] client {clientId} がゴールに到達 (合計 {arrived.Count})");
    }
}
