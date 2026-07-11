using Unity.Netcode.Components;
using UnityEngine;

/// <summary>
/// 所有者(クライアント)権限で位置を同期する NetworkTransform。
/// これにより各プレイヤーが自分のキャラを直接動かし、他クライアントへ同期される。
/// ソロ(ホスト)でもそのまま機能する。
/// </summary>
[DisallowMultipleComponent]
public class ClientNetworkTransform : NetworkTransform
{
    protected override bool OnIsServerAuthoritative() => false;
}
