using System.IO;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 「島スイム」プロトタイプのシーンをコードから丸ごと生成する。
/// メニュー: Tools/Island Swim/Build Prototype Scene
/// バッチ実行: -executeMethod PrototypeSceneBuilder.Build
/// </summary>
public static class PrototypeSceneBuilder
{
    const string ScenePath = "Assets/Scenes/Prototype.unity";
    const string PrefabDir = "Assets/Prefabs";
    const string MatDir = "Assets/Materials";
    const string PlayerPrefabPath = PrefabDir + "/Player.prefab";
    const string GameManagerPrefabPath = PrefabDir + "/GameManager.prefab";

    [MenuItem("Tools/Island Swim/Build Prototype Scene")]
    public static void Build()
    {
        EnsureDir("Assets/Scenes");
        EnsureDir(PrefabDir);
        EnsureDir(MatDir);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // --- マテリアル ---
        var waterMat = MakeMaterial("WaterMat", new Color(0.15f, 0.45f, 0.75f));
        var startMat = MakeMaterial("StartIslandMat", new Color(0.80f, 0.72f, 0.50f));
        var goalMat = MakeMaterial("GoalIslandMat", new Color(0.35f, 0.70f, 0.35f));
        var playerMat = MakeMaterial("PlayerMat", new Color(0.95f, 0.55f, 0.20f));

        // --- 水面 (当たり判定なし = 泳いで通り抜ける) ---
        var water = GameObject.CreatePrimitive(PrimitiveType.Plane);
        water.name = "Water";
        water.transform.localScale = new Vector3(40f, 1f, 40f);
        water.transform.position = Vector3.zero;
        Object.DestroyImmediate(water.GetComponent<Collider>());
        water.GetComponent<Renderer>().sharedMaterial = waterMat;

        // --- スタートの島 ---
        var startIsland = GameObject.CreatePrimitive(PrimitiveType.Cube);
        startIsland.name = "StartIsland";
        startIsland.transform.localScale = new Vector3(10f, 3f, 10f);
        startIsland.transform.position = new Vector3(0f, -1f, -12f); // 上面 y=0.5
        startIsland.GetComponent<Renderer>().sharedMaterial = startMat;

        // --- ゴールの島 ---
        var goalIsland = GameObject.CreatePrimitive(PrimitiveType.Cube);
        goalIsland.name = "GoalIsland";
        goalIsland.transform.localScale = new Vector3(12f, 3f, 12f);
        goalIsland.transform.position = new Vector3(0f, -1f, 40f);
        goalIsland.GetComponent<Renderer>().sharedMaterial = goalMat;

        // ゴールの旗(目印)
        var flag = GameObject.CreatePrimitive(PrimitiveType.Cube);
        flag.name = "GoalFlag";
        flag.transform.SetParent(goalIsland.transform, false);
        flag.transform.localScale = new Vector3(0.05f, 1.3f, 0.05f);
        flag.transform.localPosition = new Vector3(0f, 0.8f, 0f);
        var flagTop = GameObject.CreatePrimitive(PrimitiveType.Cube);
        flagTop.transform.SetParent(flag.transform, false);
        flagTop.transform.localScale = new Vector3(6f, 0.5f, 0.2f);
        flagTop.transform.localPosition = new Vector3(3f, 0.4f, 0f);
        flagTop.GetComponent<Renderer>().sharedMaterial = goalMat;

        // --- ゴール判定トリガー(島の周囲・水中まで広めに) ---
        var goalTrigger = GameObject.CreatePrimitive(PrimitiveType.Cube);
        goalTrigger.name = "GoalTrigger";
        goalTrigger.transform.position = new Vector3(0f, 1f, 40f);
        goalTrigger.transform.localScale = new Vector3(16f, 6f, 16f);
        Object.DestroyImmediate(goalTrigger.GetComponent<MeshRenderer>());
        goalTrigger.GetComponent<BoxCollider>().isTrigger = true;
        goalTrigger.AddComponent<IslandGoal>();

        // --- プレイヤープレハブ ---
        var playerPrefab = BuildPlayerPrefab(playerMat);

        // --- NetworkManager ---
        var nmGO = new GameObject("NetworkManager");
        var nm = nmGO.AddComponent<NetworkManager>();
        var utp = nmGO.AddComponent<UnityTransport>();
        if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();
        nm.NetworkConfig.NetworkTransport = utp;
        nm.NetworkConfig.PlayerPrefab = playerPrefab;
        nm.NetworkConfig.ConnectionApproval = false;
        // シーン配置の NetworkObject を一切置かない構成なのでシーン管理は不要。
        // (在シーン NetworkObject があると接続時の同期展開で NRE の原因になる)
        nm.NetworkConfig.EnableSceneManagement = false;

        // GameManager はシーンに置かず、動的スポーン用プレハブとして登録する。
        var gmPrefab = BuildGameManagerPrefab();
        RegisterNetworkPrefabs(nm);

        nmGO.AddComponent<GameHud>();
        var bootstrap = nmGO.AddComponent<GameBootstrap>();
        bootstrap.gameManagerPrefab = gmPrefab; // ホスト起動時に動的スポーン

        // --- カメラ ---
        var cam = Camera.main;
        if (cam == null)
        {
            var camGO = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = camGO.AddComponent<Camera>();
            camGO.AddComponent<AudioListener>();
        }
        cam.transform.position = new Vector3(0f, 5f, -10f);
        cam.transform.rotation = Quaternion.Euler(15f, 0f, 0f);
        if (cam.GetComponent<CameraFollow>() == null) cam.gameObject.AddComponent<CameraFollow>();

        // 保存
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);

        // ビルド設定へ登録
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[PrototypeSceneBuilder] 完了: " + ScenePath + " を生成しました。Play → Host で開始できます。");
    }

    static GameObject BuildPlayerPrefab(Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.name = "Player";
        go.GetComponent<Renderer>().sharedMaterial = mat;

        var rb = go.AddComponent<Rigidbody>();
        rb.mass = 1f;
        rb.linearDamping = 0.5f;
        rb.angularDamping = 0.5f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

        go.AddComponent<NetworkObject>();
        go.AddComponent<ClientNetworkTransform>();
        go.AddComponent<PlayerSwim>();

        var prefab = PrefabUtility.SaveAsPrefabAsset(go, PlayerPrefabPath);
        Object.DestroyImmediate(go);
        return prefab;
    }

    static void RegisterNetworkPrefabs(NetworkManager nm)
    {
        // NGO は新規ネットワークプレハブ(Player/GameManager)を DefaultNetworkPrefabs.asset へ
        // 自動追加するが、NetworkManager がそのリストを参照していないとクライアント側で
        // 「NetworkPrefab could not be found」になる。ここで明示的に参照させる。
        var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
        if (list == null)
        {
            Debug.LogWarning("[PrototypeSceneBuilder] DefaultNetworkPrefabs.asset が見つかりません。プレハブ登録をスキップしました。");
            return;
        }
        if (nm.NetworkConfig.Prefabs.NetworkPrefabsLists == null)
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists = new System.Collections.Generic.List<NetworkPrefabsList>();
        if (!nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(list))
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(list);
    }

    static GameObject BuildGameManagerPrefab()
    {
        var go = new GameObject("GameManager");
        go.AddComponent<NetworkObject>();
        go.AddComponent<GameManager>();
        var prefab = PrefabUtility.SaveAsPrefabAsset(go, GameManagerPrefabPath);
        Object.DestroyImmediate(go);
        return prefab;
    }

    static Material MakeMaterial(string name, Color color)
    {
        string path = MatDir + "/" + name + ".mat";
        // 再実行しても壊れないよう、既存があれば色だけ更新して使い回す(冪等)。
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
        {
            existing.color = color;
            return existing;
        }
        var shader = Shader.Find("Standard") ?? Shader.Find("Universal Render Pipeline/Lit");
        var mat = new Material(shader) { name = name };
        mat.color = color;
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    static void EnsureDir(string path)
    {
        if (!Directory.Exists(path))
            Directory.CreateDirectory(path);
    }
}
