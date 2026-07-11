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

    // --- 地形/島のジオメトリ(浜辺=上陸スロープを持つ) ---
    // 水面は y=0。Terrain は海底を水面下に沈め、島を海面上へ緩やかに立ち上げる。
    static readonly Vector3 TerrainPos = new Vector3(-100f, -10f, -30f);
    static readonly Vector3 TerrainSize = new Vector3(200f, 30f, 200f);
    static readonly Vector2 StartCenter = new Vector2(0f, -10f);
    static readonly Vector2 GoalCenter = new Vector2(0f, 50f);   // 島を離して間を水没させる
    const float Seabed = 0.12f;                 // 海底の基準高さ(正規化)
    const float StartAmp = 0.42f, StartRadius = 12f;
    const float GoalAmp = 0.46f, GoalRadius = 13f;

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

        // --- 地形(海底＋2つの島。島は海面から緩やかに立ち上がり浜辺=上陸スロープになる) ---
        BuildTerrain();
        float goalPeakY = TerrainPos.y + HeightNorm(GoalCenter.x, GoalCenter.y) * TerrainSize.y;

        // --- ゴールの旗(目印) ゴール島の頂上に自立(当たり判定なし) ---
        var pole = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pole.name = "GoalFlag";
        pole.transform.localScale = new Vector3(0.2f, 5f, 0.2f);
        pole.transform.position = new Vector3(GoalCenter.x, goalPeakY + 2.5f, GoalCenter.y);
        Object.DestroyImmediate(pole.GetComponent<Collider>());
        var banner = GameObject.CreatePrimitive(PrimitiveType.Cube);
        banner.name = "GoalBanner";
        banner.transform.localScale = new Vector3(2.6f, 1.4f, 0.15f);
        banner.transform.position = new Vector3(GoalCenter.x + 1.3f, goalPeakY + 4.3f, GoalCenter.y);
        Object.DestroyImmediate(banner.GetComponent<Collider>());
        banner.GetComponent<Renderer>().sharedMaterial = goalMat;

        // --- ゴール判定トリガー(ゴール島の周囲・水中まで広めに) ---
        var goalTrigger = GameObject.CreatePrimitive(PrimitiveType.Cube);
        goalTrigger.name = "GoalTrigger";
        goalTrigger.transform.position = new Vector3(GoalCenter.x, 1f, GoalCenter.y);
        goalTrigger.transform.localScale = new Vector3(28f, 10f, 28f);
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

    // ===== 地形生成 =====

    static void BuildTerrain()
    {
        EnsureDir("Assets/Terrain");
        EnsureDir("Assets/Textures");
        AssetDatabase.Refresh();

        const int hres = 257; // ハイトマップ解像度(2^n+1)
        var tData = AssetDatabase.LoadAssetAtPath<TerrainData>("Assets/Terrain/IslandTerrain.asset");
        if (tData == null)
        {
            tData = new TerrainData();
            AssetDatabase.CreateAsset(tData, "Assets/Terrain/IslandTerrain.asset");
        }
        tData.heightmapResolution = hres;
        tData.size = TerrainSize;

        // 高さ(海底＋島の緩やかな盛り上がり)
        var heights = new float[hres, hres];
        for (int zi = 0; zi < hres; zi++)
        {
            float wz = TerrainPos.z + (zi / (float)(hres - 1)) * TerrainSize.z;
            for (int xi = 0; xi < hres; xi++)
            {
                float wx = TerrainPos.x + (xi / (float)(hres - 1)) * TerrainSize.x;
                heights[zi, xi] = HeightNorm(wx, wz);
            }
        }
        tData.SetHeights(0, 0, heights);

        // レイヤー(砂・草)と、高さによるブレンド(浜辺=砂、内陸=草)
        var sand = MakeTerrainLayer("SandLayer", "Assets/Textures/Sand.png", new Color(0.85f, 0.78f, 0.55f));
        var grass = MakeTerrainLayer("GrassLayer", "Assets/Textures/Grass.png", new Color(0.32f, 0.60f, 0.32f));
        tData.terrainLayers = new[] { sand, grass };

        const int ares = 128;
        tData.alphamapResolution = ares;
        var splat = new float[ares, ares, 2];
        for (int zi = 0; zi < ares; zi++)
        {
            float wz = TerrainPos.z + (zi / (float)(ares - 1)) * TerrainSize.z;
            for (int xi = 0; xi < ares; xi++)
            {
                float wx = TerrainPos.x + (xi / (float)(ares - 1)) * TerrainSize.x;
                float y = TerrainPos.y + HeightNorm(wx, wz) * TerrainSize.y;
                float grassW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f, 3.0f, y));
                splat[zi, xi, 0] = 1f - grassW; // sand
                splat[zi, xi, 1] = grassW;      // grass
            }
        }
        tData.SetAlphamaps(0, 0, splat);
        AssetDatabase.SaveAssets();

        var go = Terrain.CreateTerrainGameObject(tData);
        go.name = "IslandTerrain";
        go.transform.position = TerrainPos;
    }

    /// <summary>正規化された地形高さ(0..1)。海底＋各島のガウス状の盛り上がり。</summary>
    static float HeightNorm(float wx, float wz)
    {
        float h = Seabed;
        h += StartAmp * Gauss(wx, wz, StartCenter, StartRadius);
        h += GoalAmp * Gauss(wx, wz, GoalCenter, GoalRadius);
        return Mathf.Clamp01(h);
    }

    static float Gauss(float wx, float wz, Vector2 c, float r)
    {
        float dx = wx - c.x, dz = wz - c.y;
        return Mathf.Exp(-(dx * dx + dz * dz) / (2f * r * r));
    }

    static TerrainLayer MakeTerrainLayer(string name, string texPath, Color color)
    {
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        if (tex == null)
        {
            var t = new Texture2D(16, 16);
            var px = new Color[16 * 16];
            for (int i = 0; i < px.Length; i++) px[i] = color;
            t.SetPixels(px);
            t.Apply();
            File.WriteAllBytes(texPath, t.EncodeToPNG());
            AssetDatabase.ImportAsset(texPath);
            tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        }
        string layerPath = "Assets/Terrain/" + name + ".terrainlayer";
        var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
        if (layer == null)
        {
            layer = new TerrainLayer();
            AssetDatabase.CreateAsset(layer, layerPath);
        }
        layer.diffuseTexture = tex;
        layer.tileSize = new Vector2(25f, 25f);
        EditorUtility.SetDirty(layer);
        return layer;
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
