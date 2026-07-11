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

    static GameObject BuildPlayerPrefab(Material unused)
    {
        // ルートは物理用のカプセル(見た目メッシュは外し、カエルの見た目を子に付ける)
        var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.name = "Player";
        Object.DestroyImmediate(go.GetComponent<MeshRenderer>());
        Object.DestroyImmediate(go.GetComponent<MeshFilter>());
        var col = go.GetComponent<CapsuleCollider>();
        col.height = 1.2f;   // カエルサイズに合わせて低め(接地/浮きの見た目が自然に)
        col.radius = 0.5f;

        var rb = go.AddComponent<Rigidbody>();
        rb.mass = 1f;
        rb.linearDamping = 0.5f;
        rb.angularDamping = 0.5f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

        go.AddComponent<NetworkObject>();
        go.AddComponent<ClientNetworkTransform>();
        var swim = go.AddComponent<PlayerSwim>();

        // --- カエルの見た目(コライダー無し。物理はルートのカプセルのまま) ---
        var frogMat = MakeMaterial("FrogMat", new Color(0.36f, 0.68f, 0.38f));
        var eyeWhiteMat = MakeMaterial("EyeWhiteMat", new Color(0.97f, 0.97f, 0.92f));
        var darkMat = MakeMaterial("DarkMat", new Color(0.08f, 0.08f, 0.10f));

        // Model: 無スケールのルート(非一様スケールで子が歪まないよう分離)。ボブ/ワドルで動かす対象
        var model = AddNode("Model", go.transform, Vector3.zero);

        // 胴(前後に長い潰し球) — 葉ノード(自身だけ非一様スケール)
        AddVisual(PrimitiveType.Sphere, "BodyMesh", model.transform,
            new Vector3(0f, 0f, 0f), new Vector3(1.0f, 0.85f, 1.3f), frogMat);
        // 口(前面の暗い線)
        AddVisual(PrimitiveType.Cube, "Mouth", model.transform,
            new Vector3(0f, -0.05f, 0.62f), new Vector3(0.5f, 0.05f, 0.06f), darkMat);

        // 目(頭上前方に出っ張る2つ)
        BuildEye(model.transform, -0.26f, frogMat, eyeWhiteMat, darkMat);
        BuildEye(model.transform, 0.26f, frogMat, eyeWhiteMat, darkMat);

        // 顔の位置(水面判定に使用)= 目のライン。カエルは目だけ水面に出して浮く
        var face = AddNode("FacePoint", model.transform, new Vector3(0f, 0.42f, 0.5f));
        swim.facePoint = face.transform;

        // 前腕(肩ピボット＋下腕)
        var frontArmL = BuildLimb("FrontArmL", model.transform,
            new Vector3(-0.42f, -0.05f, 0.32f), new Vector3(15f, 0f, 12f), 0.45f, 0.13f, frogMat);
        var frontArmR = BuildLimb("FrontArmR", model.transform,
            new Vector3(0.42f, -0.05f, 0.32f), new Vector3(15f, 0f, -12f), 0.45f, 0.13f, frogMat);
        // 後脚(腿ピボット＋脛)。外＋後ろに splay
        var backLegL = BuildLimb("BackLegL", model.transform,
            new Vector3(-0.4f, -0.1f, -0.28f), new Vector3(35f, 0f, 22f), 0.6f, 0.16f, frogMat);
        var backLegR = BuildLimb("BackLegR", model.transform,
            new Vector3(0.4f, -0.1f, -0.28f), new Vector3(35f, 0f, -22f), 0.6f, 0.16f, frogMat);

        // コードモーション
        var anim = go.AddComponent<SwimAnimator>();
        anim.body = model.transform;
        anim.frontArmL = frontArmL; anim.frontArmR = frontArmR;
        anim.backLegL = backLegL; anim.backLegR = backLegR;

        var prefab = PrefabUtility.SaveAsPrefabAsset(go, PlayerPrefabPath);
        Object.DestroyImmediate(go);
        return prefab;
    }

    /// <summary>コライダーを外した見た目専用プリミティブを子として追加する。</summary>
    static GameObject AddVisual(PrimitiveType type, string name, Transform parent,
        Vector3 localPos, Vector3 localScale, Material mat)
    {
        var v = GameObject.CreatePrimitive(type);
        v.name = name;
        Object.DestroyImmediate(v.GetComponent<Collider>());
        v.transform.SetParent(parent, false);
        v.transform.localPosition = localPos;
        v.transform.localScale = localScale;
        v.GetComponent<Renderer>().sharedMaterial = mat;
        return v;
    }

    /// <summary>空の子ノード(ピボット/マーカー)を追加する。</summary>
    static GameObject AddNode(string name, Transform parent, Vector3 localPos)
    {
        var n = new GameObject(name);
        n.transform.SetParent(parent, false);
        n.transform.localPosition = localPos;
        return n;
    }

    /// <summary>ピボット(回転の支点)＋下方向の手足メッシュ。返すのはピボット Transform。</summary>
    static Transform BuildLimb(string name, Transform parent, Vector3 pivotPos, Vector3 pivotEuler,
        float length, float radius, Material mat)
    {
        var pivot = AddNode(name, parent, pivotPos);
        pivot.transform.localEulerAngles = pivotEuler;
        var limb = AddVisual(PrimitiveType.Capsule, name + "Mesh", pivot.transform,
            new Vector3(0f, -length * 0.5f, 0f), new Vector3(radius, length * 0.5f, radius), mat);
        return pivot.transform;
    }

    /// <summary>カエルの目(緑の出っ張り＋白目＋瞳)。</summary>
    static void BuildEye(Transform parent, float x, Material bumpMat, Material whiteMat, Material pupilMat)
    {
        var bump = AddVisual(PrimitiveType.Sphere, "EyeBump", parent,
            new Vector3(x, 0.42f, 0.24f), Vector3.one * 0.34f, bumpMat);
        AddVisual(PrimitiveType.Sphere, "EyeWhite", bump.transform,
            new Vector3(0f, 0.2f, 0.5f), Vector3.one * 0.7f, whiteMat);
        AddVisual(PrimitiveType.Sphere, "Pupil", bump.transform,
            new Vector3(0f, 0.25f, 0.85f), Vector3.one * 0.34f, pupilMat);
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
