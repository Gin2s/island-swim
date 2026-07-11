# 島スイム (island-swim)

島から島へ **泳いで** 渡る協力ゲーム。ソロでもマルチでも同じ仕組みで動く。
Unity 6000.4.9f1 / Netcode for GameObjects 2.13.0。

## 遊び方(プロトタイプ)

1. Unity Hub でこのフォルダを開く。
2. `Assets/Scenes/Prototype.unity` を開く。
3. Play → 画面左上の **Host (ソロ / ホスト)** を押す。
4. 水面に浮いたプレイヤーを操作し、奥のゴールの島(緑・旗つき)まで泳ぐ。トリガーに入るとクリア表示。

### 操作
- WASD: 泳ぐ / 島の上では歩く
- Space: 浮上(水中) / ジャンプ(陸上)
- Ctrl: 潜る
- マウス: 視点

## 構成
- `Assets/Scripts/PlayerSwim.cs` — 浮力ベースのスイム/ウォーク移動(所有者のみ操作)
- `Assets/Scripts/ClientNetworkTransform.cs` — 所有者権限で位置同期(マルチ移行のため最初から採用)
- `Assets/Scripts/CameraFollow.cs` — 三人称追従カメラ
- `Assets/Scripts/GameManager.cs` — ゴール到達判定(サーバー権限)
- `Assets/Scripts/IslandGoal.cs` — ゴールの島のトリガー
- `Assets/Scripts/GameHud.cs` — Host/Client/Server 接続用の簡易 HUD
- `Assets/Editor/PrototypeSceneBuilder.cs` — シーンを丸ごと再生成(`Tools/Island Swim/Build Prototype Scene`)

## マルチプレイ検証(次段階)
- 別 PC / ビルドで **Client** を押すと同一 LAN のホストへ参加(UnityTransport の IP/Port 設定が必要)。
- 所有者権限移動なので、各クライアントが自分のキャラを直接操作できる。
