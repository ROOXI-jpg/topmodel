using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TMPro;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

/// <summary>
/// Herramienta de editor que construye automáticamente el Nivel 2 (Pasarela de Moda) en la escena nivel2:
/// escenario, ambientación, coleccionables, obstáculos, pasarela/meta, accesorios del jugador, cámara,
/// interfaz (Canvas TMP) y GameManager, todo conectado en el Inspector.
/// Menú superior de Unity: "Nivel 2".
/// Todo lo generado queda bajo los objetos "Nivel2_*" de la escena y en las carpetas
/// Assets/Prefabs/Nivel2, Assets/materiales/Nivel2 y Assets/Audio/Nivel2.
/// </summary>
public static class Nivel2Builder
{
    // ------------------------------------------------------------------ Rutas
    private const string LevelScenePath = "Assets/Scenes/nivel2.unity";
    private const string MenuScenePath = "Assets/Scenes/menu.unity";
    private const string MaterialsFolder = "Assets/materiales/Nivel2";
    private const string PrefabsFolder = "Assets/Prefabs/Nivel2";
    private const string AudioFolder = "Assets/Audio/Nivel2";
    private const string ParticleMaterialPath = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/ParticlesUnlit.mat";
    private const string DioramaPath = "Assets/lets-go-to-the-beach-beach-themed-diorama/export.fbx";
    private const string FollowCameraPrefabPath = "Assets/Starter Assets/Runtime/ThirdPersonController/Prefabs/PlayerFollowCamera.prefab";
    private const string PlayerPrefabPath = "Assets/Starter Assets/Runtime/ThirdPersonController/Prefabs/PlayerArmature.prefab";
    private const string MikuModelPath = "Assets/hatsune-miku/source/HatsuneMiku/HatsuneMiku@T-Pose.fbx";

    // ------------------------------------------------------------------ Objetos raíz generados
    private const string RootSystems = "Nivel2_Sistemas";
    private const string RootScenery = "Nivel2_Escenario";
    private const string RootCollectibles = "Nivel2_Coleccionables";
    private const string RootObstacles = "Nivel2_Obstaculos";
    private const string RootGoal = "Nivel2_Meta";
    private const string RootUI = "Nivel2_UI";
    private static readonly string[] GeneratedRoots = { RootSystems, RootScenery, RootCollectibles, RootObstacles, RootGoal, RootUI };
    private const string AccessoryPrefix = "Accesorio_";

    // ------------------------------------------------------------------ Paleta
    private static readonly Color Pink = new Color(1f, 0.42f, 0.7f);
    private static readonly Color HotPink = new Color(0.95f, 0.12f, 0.55f);
    private static readonly Color Gold = new Color(1f, 0.78f, 0.25f);
    private static readonly Color Lilac = new Color(0.72f, 0.52f, 0.95f);
    private static readonly Color Cream = new Color(1f, 0.96f, 0.9f);
    private static readonly Color Turquoise = new Color(0.2f, 0.82f, 0.8f);
    private static readonly Color Leaf = new Color(0.24f, 0.62f, 0.26f);
    private static readonly Color DarkLeaf = new Color(0.13f, 0.42f, 0.18f);
    private static readonly Color Bark = new Color(0.45f, 0.3f, 0.18f);
    private static readonly Color Sand = new Color(0.93f, 0.83f, 0.6f);
    private static readonly Color MudColor = new Color(0.36f, 0.24f, 0.13f);
    private static readonly Color PaintColor = new Color(0.82f, 0.1f, 0.78f);
    private static readonly Color CarpetRed = new Color(0.72f, 0.04f, 0.1f);

    private static readonly Dictionary<string, Material> MaterialCache = new Dictionary<string, Material>();
    private static bool regenerateAssets;
    private static Action pendingAfterTmpImport;
    private static Sprite uiSprite;

    private sealed class Sounds
    {
        public AudioClip Pickup, Heal, Hurt, Splash, Snip, Victory, GameOver;
    }

    private sealed class Effects
    {
        public GameObject Sparkle, Mud, Paint, Water;
    }

    /// <summary>Medidas del recorrido calculadas a partir del suelo de la escena.</summary>
    private struct Layout
    {
        public const float HalfPath = 3.5f; // Mitad del ancho del camino.
        public const float WallX = 4.0f;    // Distancia del centro a los setos.

        public Bounds Ground;
        public float CenterX, GroundY, StartZ, EndZ, RunwayStartZ, CourseLength;

        /// <summary>t = 0 inicio del recorrido, t = 1 entrada a la pasarela.</summary>
        public float Z(float t) => StartZ + t * CourseLength;
    }

    // ==================================================================
    // Menús
    // ==================================================================

    [MenuItem("Nivel 2/Construir nivel", priority = 0)]
    public static void BuildMenu() => Build(false);

    [MenuItem("Nivel 2/Reconstruir todo (regenera prefabs, materiales y sonidos)", priority = 1)]
    public static void RebuildAllMenu()
    {
        if (EditorUtility.DisplayDialog("Nivel 2",
                "Se volverán a crear los prefabs, materiales y sonidos del Nivel 2 (perderás los cambios que les hayas hecho) y se reconstruirá la escena.\n\n¿Continuar?",
                "Sí, reconstruir", "Cancelar"))
        {
            Build(true);
        }
    }

    [MenuItem("Nivel 2/Cambiar personaje a Hatsune Miku", priority = 10)]
    public static void SwapToMikuMenu() => SwapCharacter(MikuModelPath, 1.7f);

    // Textos de los letreros que mencionan obstáculos (y los antiguos, para actualizarlos).
    private const string SignHazards = "¡Cuidado! El esmalte y los cangrejos arruinan tu outfit";
    private const string SignJump = "¡Salta las tijeras con ESPACIO!";
    private const string SignTiming = "Perchas, agujas y aspersores: ¡calcula tu paso!";
    private static readonly (string oldText, string newText)[] SignUpdates =
    {
        ("¡Cuidado! El lodo y la pintura arruinan tu outfit", SignHazards),
        ("¡Salta la rama con ESPACIO!", SignJump),
        ("Las barreras se mueven: ¡calcula tu paso!", SignTiming)
    };

    /// <summary>
    /// Borra y vuelve a crear SOLO los obstáculos (Nivel2_Obstaculos) de nivel2 y actualiza los letreros.
    /// No toca el escenario, los coleccionables, la pasarela, el jugador ni la UI.
    /// </summary>
    [MenuItem("Nivel 2/Cambiar obstáculos (reconstruye solo los obstáculos)", priority = 11)]
    public static void RebuildObstaclesMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Nivel 2", "Detén el modo Play antes de cambiar los obstáculos.", "OK");
            return;
        }

        if (!OpenLevelScene(out Scene scene)) return;

        regenerateAssets = false;
        MaterialCache.Clear();
        Random.InitState(2026);

        Transform obstacles;
        try
        {
            ShowProgress("Preparando...", 0.1f);
            EnsureFolder(MaterialsFolder);
            EnsureFolder(AudioFolder);
            EnsureFolder(PrefabsFolder + "/Obstaculos");
            EnsureFolder(PrefabsFolder + "/Efectos");

            TryFindGroundBounds(scene, out Bounds bounds);
            Layout layout = CreateLayout(bounds);

            // Quitar los obstáculos anteriores conservando el lugar en la Hierarchy.
            int siblingIndex = -1;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != RootObstacles) continue;
                siblingIndex = root.transform.GetSiblingIndex();
                Object.DestroyImmediate(root);
            }

            ShowProgress("Creando sonidos y efectos...", 0.3f);
            Sounds sounds = CreateSounds();
            Effects effects = CreateEffects();

            ShowProgress("Colocando los obstáculos nuevos...", 0.6f);
            obstacles = new GameObject(RootObstacles).transform;
            if (siblingIndex >= 0) obstacles.SetSiblingIndex(siblingIndex);
            BuildObstacles(layout, obstacles, sounds, effects);

            ShowProgress("Actualizando letreros y guardando...", 0.9f);
            UpdateSignTexts(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
        }
        catch (Exception exception)
        {
            EditorUtility.ClearProgressBar();
            Debug.LogException(exception);
            EditorUtility.DisplayDialog("Nivel 2", "Ocurrió un error al cambiar los obstáculos:\n" + exception.Message + "\n\nRevisa la consola.", "OK");
            return;
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        Selection.activeGameObject = obstacles.gameObject;
        Debug.Log("[Nivel2Builder] Obstáculos nuevos colocados en " + LevelScenePath);
        EditorUtility.DisplayDialog("Obstáculos nuevos",
            "Listo, el recorrido ahora tiene:\n\n" +
            "• Esmalte de uñas derramado (daño continuo)\n" +
            "• Cangrejos que caminan de lado a lado\n" +
            "• Máquina de coser con agujas que suben y bajan\n" +
            "• Tijeras gigantes que giran (sáltalas)\n" +
            "• Perchas con vestido que se balancean\n" +
            "• Aspersores que se encienden y apagan\n\n" +
            "Prefabs en Assets/Prefabs/Nivel2/Obstaculos. La escena se guardó: pulsa Play para probar.",
            "¡A probar!");
    }

    private static void UpdateSignTexts(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (TextMeshPro label in root.GetComponentsInChildren<TextMeshPro>(true))
            {
                foreach (var (oldText, newText) in SignUpdates)
                {
                    if (label.text != oldText) continue;
                    label.text = newText;
                    EditorUtility.SetDirty(label);
                }
            }
        }
    }

    [MenuItem("Nivel 2/Borrar objetos generados de la escena", priority = 20)]
    public static void CleanupMenu()
    {
        if (!EditorUtility.DisplayDialog("Nivel 2",
                "Se borrarán de la escena abierta los objetos Nivel2_* y los accesorios del jugador.\n(Los prefabs y materiales se conservan. Si no guardas la escena, puedes deshacerlo cerrándola sin guardar.)",
                "Borrar", "Cancelar"))
        {
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        CleanupScene(scene, FindPlayer(scene));
        EditorSceneManager.MarkSceneDirty(scene);
    }

    // ==================================================================
    // Construcción principal
    // ==================================================================

    public static void Build(bool regenerate)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Nivel 2", "Detén el modo Play antes de construir el nivel.", "OK");
            return;
        }

        if (!EnsureTmpEssentials(() => Build(regenerate))) return;
        if (!OpenLevelScene(out Scene scene)) return;

        regenerateAssets = regenerate;
        MaterialCache.Clear();
        uiSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        Random.InitState(2026);

        GameManager gameManager;
        try
        {
            ShowProgress("Preparando carpetas...", 0.05f);
            EnsureFolder(MaterialsFolder);
            EnsureFolder(AudioFolder);
            EnsureFolder(PrefabsFolder + "/Coleccionables");
            EnsureFolder(PrefabsFolder + "/Obstaculos");
            EnsureFolder(PrefabsFolder + "/Ambientacion");
            EnsureFolder(PrefabsFolder + "/Efectos");

            GameObject player = FindPlayer(scene);
            CleanupScene(scene, player);

            ShowProgress("Generando sonidos...", 0.1f);
            Sounds sounds = CreateSounds();

            ShowProgress("Creando efectos de partículas...", 0.15f);
            Effects effects = CreateEffects();

            Transform systems = new GameObject(RootSystems).transform;
            Transform scenery = new GameObject(RootScenery).transform;
            Transform collectibles = new GameObject(RootCollectibles).transform;
            Transform obstacles = new GameObject(RootObstacles).transform;
            Transform goal = new GameObject(RootGoal).transform;

            ShowProgress("Construyendo el escenario...", 0.25f);
            Layout layout = BuildGround(scene, scenery);
            BuildCorridor(layout, scenery);
            BuildEnvironment(layout, scenery);

            ShowProgress("Colocando coleccionables...", 0.45f);
            BuildCollectibles(layout, collectibles, sounds, effects);

            ShowProgress("Colocando obstáculos...", 0.55f);
            BuildObstacles(layout, obstacles, sounds, effects);

            ShowProgress("Construyendo la pasarela...", 0.65f);
            BuildRunway(layout, goal);

            ShowProgress("Configurando al jugador...", 0.75f);
            if (player == null) player = CreatePlayer();
            PlayerHealth health = SetupPlayer(player, layout, sounds);

            ShowProgress("Configurando la cámara...", 0.8f);
            SetupCamera(scene, player, systems);

            ShowProgress("Creando la interfaz...", 0.88f);
            gameManager = BuildSystemsAndUI(systems, health, sounds);

            ShowProgress("Guardando...", 0.95f);
            EnsureBuildScenes();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
        }
        catch (Exception exception)
        {
            EditorUtility.ClearProgressBar();
            Debug.LogException(exception);
            EditorUtility.DisplayDialog("Nivel 2", "Ocurrió un error al construir el nivel:\n" + exception.Message + "\n\nRevisa la consola.", "OK");
            return;
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }

        Selection.activeGameObject = gameManager.gameObject;
        Debug.Log("[Nivel2Builder] Nivel 2 construido y guardado en " + LevelScenePath);
        EditorUtility.DisplayDialog("Nivel 2 listo",
            "Se construyó el Nivel 2 y se guardó la escena.\n\n" +
            "• Pulsa Play para probarlo.\n" +
            "• Lo generado está en los objetos Nivel2_* de la Hierarchy.\n" +
            "• Prefabs: Assets/Prefabs/Nivel2 (edítalos y se actualiza todo el nivel).\n" +
            "• Accesorios del personaje: objetos 'Accesorio_*' dentro de los huesos del jugador.",
            "¡A probar!");
    }

    private static void ShowProgress(string message, float progress)
    {
        EditorUtility.DisplayProgressBar("Construyendo Nivel 2", message, progress);
    }

    // ==================================================================
    // Preparación: TMP, escena, limpieza
    // ==================================================================

    /// <summary>Importa los TMP Essential Resources si faltan. Devuelve true si ya están listos.</summary>
    private static bool EnsureTmpEssentials(Action onReady)
    {
        if (Resources.Load<TMP_Settings>("TMP Settings") != null) return true;

        if (!EditorUtility.DisplayDialog("Nivel 2",
                "TextMeshPro necesita sus recursos básicos (TMP Essential Resources) para mostrar textos.\nSe importarán ahora y después se construirá el nivel automáticamente.",
                "Importar y continuar", "Cancelar"))
        {
            return false;
        }

        pendingAfterTmpImport = onReady;
        AssetDatabase.importPackageCompleted += OnPackageImported;
        AssetDatabase.importPackageFailed += OnPackageFailed;
        TMP_PackageResourceImporter.ImportResources(true, false, false);
        return false;
    }

    private static void OnPackageImported(string packageName)
    {
        if (!packageName.Contains("TMP Essential")) return;
        UnsubscribeImportCallbacks();

        // Igual que la ventana oficial de TMP: marca la versión para que no vuelva a pedir la importación.
        TMP_Settings settings = Resources.Load<TMP_Settings>("TMP Settings");
        if (settings != null)
        {
            MethodInfo setVersion = typeof(TMP_Settings).GetMethod("SetAssetVersion", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (setVersion != null) setVersion.Invoke(settings, null);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
        }

        Action next = pendingAfterTmpImport;
        pendingAfterTmpImport = null;
        if (next != null) EditorApplication.delayCall += () => next();
    }

    private static void OnPackageFailed(string packageName, string error)
    {
        if (!packageName.Contains("TMP Essential")) return;
        UnsubscribeImportCallbacks();
        pendingAfterTmpImport = null;
        EditorUtility.DisplayDialog("Nivel 2", "No se pudieron importar los TMP Essential Resources:\n" + error +
                                                "\n\nImpórtalos desde Window > TextMeshPro > Import TMP Essential Resources y vuelve a usar Nivel 2 > Construir nivel.", "OK");
    }

    private static void UnsubscribeImportCallbacks()
    {
        AssetDatabase.importPackageCompleted -= OnPackageImported;
        AssetDatabase.importPackageFailed -= OnPackageFailed;
    }

    private static bool OpenLevelScene(out Scene scene)
    {
        scene = SceneManager.GetActiveScene();
        if (scene.path == LevelScenePath) return true;

        if (!File.Exists(LevelScenePath))
        {
            EditorUtility.DisplayDialog("Nivel 2", "No se encontró la escena " + LevelScenePath, "OK");
            return false;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
        scene = EditorSceneManager.OpenScene(LevelScenePath, OpenSceneMode.Single);
        return scene.IsValid();
    }

    private static void CleanupScene(Scene scene, GameObject player)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (Array.IndexOf(GeneratedRoots, root.name) >= 0) Object.DestroyImmediate(root);
        }

        if (player != null) RemoveAccessories(player);
    }

    private static void RemoveAccessories(GameObject player)
    {
        var accessories = new List<GameObject>();
        foreach (Transform child in player.GetComponentsInChildren<Transform>(true))
        {
            if (child.name.StartsWith(AccessoryPrefix, StringComparison.Ordinal)) accessories.Add(child.gameObject);
        }

        foreach (GameObject accessory in accessories)
        {
            if (accessory != null) Object.DestroyImmediate(accessory);
        }
    }

    // ==================================================================
    // Cambio de personaje (modelo con esqueleto humanoide, ej. de Mixamo)
    // ==================================================================

    /// <summary>
    /// Cambia el modelo visual del jugador por otro FBX humanoide: lo importa como Humanoid,
    /// quita el modelo anterior (ej. Scorpion), lo escala a la altura indicada, asigna su Avatar
    /// al Animator del PlayerArmature y vuelve a colocar los accesorios en sus huesos.
    /// Trabaja sobre la escena abierta (si no tiene jugador, abre nivel2).
    /// </summary>
    public static void SwapCharacter(string modelPath, float targetHeight)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Cambiar personaje", "Detén el modo Play antes de cambiar el personaje.", "OK");
            return;
        }

        // 1) El modelo debe importarse como Humanoid para usar las animaciones de Starter Assets.
        var importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (importer == null)
        {
            EditorUtility.DisplayDialog("Cambiar personaje", "No se encontró el modelo:\n" + modelPath, "OK");
            return;
        }

        if (importer.animationType != ModelImporterAnimationType.Human || importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.SaveAndReimport();
        }

        Avatar avatar = null;
        foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(modelPath))
        {
            if (asset is Avatar found) avatar = found;
        }

        if (avatar == null || !avatar.isValid || !avatar.isHuman)
        {
            EditorUtility.DisplayDialog("Cambiar personaje",
                "Unity no pudo crear un Avatar humanoide para este modelo.\n\nSelecciónalo en Project > pestaña Rig > Configure... y revisa los huesos marcados en rojo.",
                "OK");
            return;
        }

        var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);

        // 2) Escena y jugador.
        Scene scene = SceneManager.GetActiveScene();
        GameObject player = FindPlayer(scene);
        if (player == null)
        {
            if (!OpenLevelScene(out scene)) return;
            player = FindPlayer(scene);
        }

        if (player == null)
        {
            EditorUtility.DisplayDialog("Cambiar personaje", "No hay un jugador (tag 'Player') en la escena abierta.", "OK");
            return;
        }

        Animator animator = player.GetComponent<Animator>();
        if (animator == null)
        {
            EditorUtility.DisplayDialog("Cambiar personaje", "El jugador no tiene componente Animator.", "OK");
            return;
        }

        // 3) Quitar el modelo anterior (hijos añadidos al PlayerArmature que tengan malla con huesos).
        //    Se borra (no solo se desactiva) porque comparte nombres de huesos con el nuevo y confundiría al Animator.
        RemoveAccessories(player);
        bool isPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(player);
        var oldModels = new List<GameObject>();
        foreach (Transform child in player.transform)
        {
            if (child.name == "Geometry" || child.name == "Skeleton" || child.name == "PlayerCameraRoot") continue;
            bool addedByUser = !isPrefabInstance || PrefabUtility.IsAddedGameObjectOverride(child.gameObject);
            if (addedByUser && child.GetComponentInChildren<SkinnedMeshRenderer>(true) != null) oldModels.Add(child.gameObject);
        }

        var removedNames = new List<string>();
        foreach (GameObject old in oldModels)
        {
            string oldName = old.name;
            try
            {
                Object.DestroyImmediate(old);
                removedNames.Add(oldName);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("Cambiar personaje",
                    $"No se pudo quitar '{oldName}' automáticamente.\n\nBórralo a mano en la Hierarchy (clic derecho > Delete dentro de {player.name}) y vuelve a usar Nivel 2 > Cambiar personaje a Hatsune Miku.",
                    "OK");
                return;
            }
        }

        // 4) Nuevo modelo como hijo del jugador, escalado a la altura deseada.
        var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, player.transform);
        model.name = modelAsset.name;
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;

        float height = RendererBounds(model).size.y;
        if (height > 0.001f) model.transform.localScale = Vector3.one * (targetHeight / height);

        // El Animator del PlayerArmature es el que anima; el del modelo se apaga para que no interfiera.
        Animator modelAnimator = model.GetComponent<Animator>();
        if (modelAnimator != null) modelAnimator.enabled = false;

        // 5) El Animator del jugador usa el Avatar del nuevo modelo.
        animator.avatar = avatar;
        PrefabUtility.RecordPrefabInstancePropertyModifications(animator);
        animator.Rebind();

        // 6) Accesorios en los huesos del nuevo personaje (si el jugador ya tiene PlayerHealth).
        PlayerHealth health = player.GetComponent<PlayerHealth>();
        if (health != null) BuildAccessories(player, health);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = model;

        Debug.Log($"[Nivel2Builder] Personaje cambiado a '{model.name}' (escala {model.transform.localScale.x:0.###}). " +
                  (removedNames.Count > 0 ? "Modelo anterior quitado: " + string.Join(", ", removedNames) : "No había modelo anterior."));
        EditorUtility.DisplayDialog("Cambiar personaje",
            $"Listo: el jugador ahora es '{model.name}'.\n\n" +
            (removedNames.Count > 0 ? "Se quitó: " + string.Join(", ", removedNames) + "\n" : "") +
            $"Altura ajustada a {targetHeight:0.##} m. Si la quieres más grande o pequeña, cambia la escala de '{model.name}' dentro de {player.name}.\n\n" +
            "La escena se guardó. Pulsa Play para probar.",
            "OK");
    }

    private static GameObject FindPlayer(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.CompareTag("Player") && t.GetComponent<CharacterController>() != null) return t.gameObject;
            }
        }

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "PlayerArmature") return root;
        }

        return null;
    }

    private static GameObject CreatePlayer()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (prefab == null) throw new InvalidOperationException("No hay jugador en la escena y no se encontró " + PlayerPrefabPath);
        var player = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        player.name = "PlayerArmature";
        return player;
    }

    // ==================================================================
    // Suelo, isla y mar
    // ==================================================================

    private static readonly Bounds DefaultGroundBounds = new Bounds(Vector3.zero, new Vector3(40f, 0.01f, 130f));

    /// <summary>Busca el "Plane" de la escena y devuelve sus límites si es lo bastante grande.</summary>
    private static bool TryFindGroundBounds(Scene scene, out Bounds bounds)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name != "Plane" || !root.activeInHierarchy || !root.TryGetComponent(out Renderer groundRenderer)) continue;
            bounds = groundRenderer.bounds;
            if (bounds.size.x >= 20f && bounds.size.z >= 80f) return true;
        }

        bounds = DefaultGroundBounds;
        return false;
    }

    private static Layout CreateLayout(Bounds bounds)
    {
        var layout = new Layout
        {
            Ground = bounds,
            CenterX = bounds.center.x,
            GroundY = bounds.max.y,
            StartZ = bounds.min.z + 7f,
            EndZ = bounds.max.z - 2f
        };
        layout.RunwayStartZ = layout.EndZ - 20f;
        layout.CourseLength = layout.RunwayStartZ - 2f - layout.StartZ;
        return layout;
    }

    private static Layout BuildGround(Scene scene, Transform parent)
    {
        if (!TryFindGroundBounds(scene, out Bounds bounds))
        {
            // No hay un suelo suficientemente grande: creamos uno de 40 x 130 m.
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Suelo_Nivel2";
            ground.transform.SetParent(parent, false);
            ground.transform.localScale = new Vector3(4f, 1f, 13f);
            ground.GetComponent<Renderer>().sharedMaterial = Mat("Mat_Pasto", new Color(0.45f, 0.72f, 0.35f), 0.1f);
            bounds = DefaultGroundBounds;
        }

        Layout layout = CreateLayout(bounds);
        float gy = layout.GroundY;

        // Base de la isla (da grosor al plano) y mar alrededor.
        Prim(PrimitiveType.Cube, "Isla_Base", parent, new Vector3(bounds.center.x, gy - 1.12f, bounds.center.z),
            new Vector3(bounds.size.x, 2.2f, bounds.size.z), Mat("Mat_Arena", Sand, 0.15f));
        Prim(PrimitiveType.Plane, "Mar", parent, new Vector3(bounds.center.x, gy - 1f, bounds.center.z),
            new Vector3(60f, 1f, 60f), Mat("Mat_Mar", new Color(0.12f, 0.55f, 0.8f), 0.92f));

        return layout;
    }

    // ==================================================================
    // Camino con setos, faroles, letreros y arco de inicio
    // ==================================================================

    private static void BuildCorridor(Layout l, Transform scenery)
    {
        Transform parent = Group("Camino", scenery);
        float cx = l.CenterX, gy = l.GroundY;
        float wallStart = l.StartZ - 3.4f;
        float wallEnd = l.RunwayStartZ;

        // Camino de arena (solo visual; el suelo da la colisión).
        Prim(PrimitiveType.Cube, "Camino_Arena", parent, new Vector3(cx, gy + 0.006f, (wallStart + wallEnd) * 0.5f),
            new Vector3(Layout.WallX * 2f - 0.6f, 0.01f, wallEnd - wallStart), Mat("Mat_Camino", new Color(0.97f, 0.9f, 0.76f), 0.1f));

        // Setos laterales (paredes del recorrido).
        GameObject hedge = HedgePrefab();
        Transform hedges = Group("Setos", parent);
        for (float z = wallStart; z < wallEnd - 0.01f; z += 4f)
        {
            float length = Mathf.Min(4f, wallEnd - z);
            foreach (float side in new[] { -1f, 1f })
            {
                GameObject segment = Spawn(hedge, hedges, new Vector3(cx + side * Layout.WallX, gy, z + length * 0.5f));
                segment.transform.localScale = new Vector3(1f, 1f, length / 4f);
            }
        }

        // Seto trasero (cierra el inicio).
        foreach (float side in new[] { -1f, 1f })
        {
            GameObject back = Spawn(hedge, hedges, new Vector3(cx + side * 2.2f, gy, wallStart - 0.4f), 90f);
            back.transform.localScale = new Vector3(1f, 1f, 1.1f);
        }

        // Faroles a ambos lados.
        GameObject lamp = LampPrefab();
        Transform lamps = Group("Faroles", parent);
        for (float z = l.StartZ; z < wallEnd - 2f; z += 14f)
        {
            Spawn(lamp, lamps, new Vector3(cx - Layout.WallX - 0.9f, gy, z));
            if (z + 7f < wallEnd - 2f)
                Spawn(lamp, lamps, new Vector3(cx + Layout.WallX + 0.9f, gy, z + 7f));
        }

        // Letreros con indicaciones.
        Transform signs = Group("Letreros", parent);
        BuildSign(signs, new Vector3(cx + Layout.WallX, gy, l.Z(0.02f)), "¡Recoge prendas y accesorios para ganar ESTILO!");
        BuildSign(signs, new Vector3(cx - Layout.WallX, gy, l.Z(0.09f)), SignHazards);
        BuildSign(signs, new Vector3(cx + Layout.WallX, gy, l.Z(0.52f)), SignJump);
        BuildSign(signs, new Vector3(cx - Layout.WallX, gy, l.Z(0.65f)), SignTiming);

        // Arco de inicio.
        BuildArch(parent, "Arco_Inicio", new Vector3(cx, gy, l.StartZ + 1.5f), 3.3f, 3.4f, "¡A DESFILAR!", Mat("Mat_Rosa", Pink, 0.6f, 0f, Pink * 0.15f));
    }

    private static void BuildSign(Transform parent, Vector3 basePosition, string text)
    {
        Transform sign = Group("Letrero", parent);
        sign.position = basePosition;
        Prim(PrimitiveType.Cylinder, "Poste", sign, new Vector3(0f, 1f, 0f), new Vector3(0.1f, 1f, 0.1f), Mat("Mat_Madera", Bark, 0.2f));
        Prim(PrimitiveType.Cube, "Tabla", sign, new Vector3(0f, 2.25f, 0f), new Vector3(2.5f, 1f, 0.08f), Mat("Mat_Blanco", Cream, 0.5f));
        Prim(PrimitiveType.Cube, "Marco", sign, new Vector3(0f, 2.25f, 0.01f), new Vector3(2.62f, 1.12f, 0.06f), Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f));
        Label3D("Texto", text, sign, basePosition + new Vector3(0f, 2.25f, -0.06f), new Vector2(2.3f, 0.85f), new Color(0.55f, 0.08f, 0.35f), 2.5f);
    }

    private static void BuildArch(Transform parent, string name, Vector3 basePosition, float halfWidth, float height, string text, Material beamMaterial)
    {
        Transform arch = Group(name, parent);
        arch.position = basePosition;
        Material white = Mat("Mat_Blanco", Cream, 0.5f);
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);

        foreach (float side in new[] { -1f, 1f })
        {
            Prim(PrimitiveType.Cylinder, "Columna", arch, new Vector3(side * halfWidth, height * 0.5f, 0f), new Vector3(0.4f, height * 0.5f, 0.4f), white, null, true);
            Prim(PrimitiveType.Sphere, "Remate", arch, new Vector3(side * halfWidth, height + 0.5f, 0f), Vector3.one * 0.55f, gold);
        }

        Prim(PrimitiveType.Cube, "Viga", arch, new Vector3(0f, height, 0f), new Vector3(halfWidth * 2f + 0.6f, 0.7f, 0.5f), beamMaterial);

        // Foquitos dorados bajo la viga.
        Material bulb = Mat("Mat_Foquito", Gold, 0.9f, 0f, Gold * 2.2f);
        for (int i = 0; i <= 8; i++)
        {
            float x = Mathf.Lerp(-halfWidth, halfWidth, i / 8f);
            Prim(PrimitiveType.Sphere, "Foquito", arch, new Vector3(x, height - 0.42f, -0.2f), Vector3.one * 0.14f, bulb);
        }

        Label3D("Texto", text, arch, basePosition + new Vector3(0f, height, -0.27f), new Vector2(halfWidth * 2f, 0.6f), Color.white, 6f);
    }

    // ==================================================================
    // Ambientación: árboles, palmeras, rocas, flores, sombrillas, diorama
    // ==================================================================

    private static void BuildEnvironment(Layout l, Transform scenery)
    {
        Transform parent = Group("Ambientacion", scenery);
        var taken = new List<Vector3>();

        // Los faroles ya ocupan sitio junto al camino.
        for (float z = l.StartZ; z < l.RunwayStartZ; z += 7f)
        {
            taken.Add(new Vector3(l.CenterX - Layout.WallX - 0.9f, 0f, z));
            taken.Add(new Vector3(l.CenterX + Layout.WallX + 0.9f, 0f, z));
        }

        GameObject palm = PalmPrefab();
        GameObject tree = GardenTreePrefab();
        GameObject rock = RockPrefab();
        GameObject bush = BushPrefab();
        GameObject[] flowers =
        {
            FlowersPrefab("Flores_Rosas", Mat("Mat_FlorRosa", Pink, 0.4f)),
            FlowersPrefab("Flores_Amarillas", Mat("Mat_FlorAmarilla", new Color(1f, 0.88f, 0.3f), 0.4f)),
            FlowersPrefab("Flores_Lilas", Mat("Mat_FlorLila", Lilac, 0.4f))
        };
        GameObject[] umbrellas =
        {
            UmbrellaPrefab("Sombrilla_Rosa", Mat("Mat_Rosa", Pink, 0.6f, 0f, Pink * 0.15f), Mat("Mat_Turquesa", Turquoise, 0.4f)),
            UmbrellaPrefab("Sombrilla_Turquesa", Mat("Mat_Turquesa", Turquoise, 0.4f), Mat("Mat_Rosa", Pink, 0.6f, 0f, Pink * 0.15f))
        };

        Scatter(l, Group("Palmeras", parent), taken, 12, 4f, new Vector2(0.9f, 1.25f), i => palm, false);
        Scatter(l, Group("Arboles", parent), taken, 10, 4.5f, new Vector2(0.85f, 1.2f), i => tree, false);
        Scatter(l, Group("Sombrillas", parent), taken, 6, 5f, new Vector2(1f, 1f), i => umbrellas[i % umbrellas.Length], true);
        Scatter(l, Group("Rocas", parent), taken, 16, 2.5f, new Vector2(0.6f, 1.6f), i => rock, false);
        Scatter(l, Group("Arbustos", parent), taken, 16, 2f, new Vector2(0.8f, 1.3f), i => bush, false);
        Scatter(l, Group("Flores", parent), taken, 26, 1.6f, new Vector2(0.9f, 1.3f), i => flowers[i % flowers.Length], false, 5.2f);

        PlaceDiorama(l, parent);
    }

    private static void Scatter(Layout l, Transform parent, List<Vector3> taken, int count, float spacing, Vector2 scaleRange,
        Func<int, GameObject> prefabFor, bool rightSideOnly, float minSideDistance = 6.5f)
    {
        Bounds g = l.Ground;
        int placed = 0;
        int attempts = 0;

        while (placed < count && attempts < count * 60)
        {
            attempts++;
            bool right = rightSideOnly || Random.value > 0.5f;
            float x = right
                ? Random.Range(l.CenterX + minSideDistance, g.max.x - 1.5f)
                : Random.Range(g.min.x + 1.5f, l.CenterX - minSideDistance);
            float z = Random.Range(g.min.z + 2f, g.max.z - 2f);

            // Deja libre la zona del público junto a la pasarela.
            if (z > l.RunwayStartZ - 2f && Mathf.Abs(x - l.CenterX) < 10.5f) continue;

            var position = new Vector3(x, l.GroundY, z);
            if (TooClose(position, taken, spacing)) continue;

            taken.Add(position);
            Spawn(prefabFor(placed), parent, position, Random.Range(0f, 360f), Random.Range(scaleRange.x, scaleRange.y));
            placed++;
        }
    }

    private static bool TooClose(Vector3 position, List<Vector3> taken, float spacing)
    {
        float minSqr = spacing * spacing;
        foreach (Vector3 other in taken)
        {
            float dx = other.x - position.x;
            float dz = other.z - position.z;
            if (dx * dx + dz * dz < minSqr) return true;
        }
        return false;
    }

    /// <summary>Coloca el diorama de playa (si existe) como islita decorativa en el mar.</summary>
    private static void PlaceDiorama(Layout l, Transform parent)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(DioramaPath);
        if (asset == null) return;

        var diorama = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        diorama.name = "Diorama_Playa";
        diorama.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, -90f, 0f));
        diorama.transform.localScale = Vector3.one;

        Bounds bounds = RendererBounds(diorama);
        float size = Mathf.Max(bounds.size.x, bounds.size.z);
        if (size < 0.001f)
        {
            Object.DestroyImmediate(diorama);
            return;
        }

        diorama.transform.localScale = Vector3.one * (26f / size);
        bounds = RendererBounds(diorama);
        var target = new Vector3(l.Ground.max.x + bounds.extents.x + 5f, l.GroundY - 1.2f, l.Ground.center.z);
        diorama.transform.position += target - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
    }

    // ==================================================================
    // Coleccionables
    // ==================================================================

    private static void BuildCollectibles(Layout l, Transform parent, Sounds s, Effects fx)
    {
        GameObject glasses = CollectiblePrefab("Col_Lentes", "Lentes", AccessoryType.Lentes, 25, 0f, s, fx, m => BuildGlasses(m, 1.5f));
        GameObject earrings = CollectiblePrefab("Col_Aretes", "Aretes", AccessoryType.Aretes, 20, 0f, s, fx, m => BuildEarrings(m, 1.8f, 0.28f));
        GameObject perfume = CollectiblePrefab("Col_Perfume", "Perfume", AccessoryType.Ninguno, 10, 25f, s, fx, m => BuildPerfume(m, 1.4f));
        GameObject bag = CollectiblePrefab("Col_Bolso", "Bolso", AccessoryType.Bolso, 40, 0f, s, fx, m => BuildBag(m, 1.2f));
        GameObject necklace = CollectiblePrefab("Col_Collar", "Collar", AccessoryType.Collar, 30, 0f, s, fx, m =>
        {
            Transform ring = Group("Anillo", m);
            ring.localRotation = Quaternion.Euler(-65f, 0f, 0f);
            BuildNecklace(ring, 1.3f);
        });
        GameObject heels = CollectiblePrefab("Col_Tacones", "Tacones", AccessoryType.Tacones, 50, 0f, s, fx, m => BuildHeelsDisplay(m, 1f));
        GameObject crown = CollectiblePrefab("Col_Corona", "Corona", AccessoryType.Corona, 100, 0f, s, fx, m => BuildCrown(m, 1f));
        GameObject hat = CollectiblePrefab("Col_Sombrero", "Sombrero", AccessoryType.Sombrero, 35, 0f, s, fx, m => BuildHat(m, 1f));
        GameObject dress = CollectiblePrefab("Col_Vestido", "Vestido", AccessoryType.Vestido, 60, 0f, s, fx, m => BuildDress(m, 1.3f));

        var items = new (GameObject prefab, float t, float x)[]
        {
            (glasses, 0.06f, 0f),
            (earrings, 0.15f, -2.2f),
            (perfume, 0.23f, 2.3f),
            (bag, 0.31f, -2.4f),
            (necklace, 0.40f, 2.2f),
            (heels, 0.50f, 0f),
            (crown, 0.62f, 0f),
            (perfume, 0.72f, -2.5f),
            (hat, 0.80f, 2.4f),
            (dress, 0.93f, -0.3f)
        };

        foreach (var (prefab, t, x) in items)
        {
            Spawn(prefab, parent, new Vector3(l.CenterX + x, l.GroundY + 1f, l.Z(t)), Random.Range(0f, 360f));
        }
    }

    private static GameObject CollectiblePrefab(string prefabName, string itemName, AccessoryType type, int points, float heal,
        Sounds s, Effects fx, Action<Transform> buildModel)
    {
        return GetOrCreatePrefab($"{PrefabsFolder}/Coleccionables/{prefabName}.prefab", () =>
        {
            var root = new GameObject(prefabName);
            var trigger = root.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            trigger.radius = 0.9f;

            var collectible = root.AddComponent<FashionCollectible>();
            Wire(collectible,
                ("itemName", itemName),
                ("accessoryType", type),
                ("stylePoints", points),
                ("glamourRestore", heal),
                ("rotationSpeed", 90f),
                ("bobHeight", 0.25f),
                ("bobSpeed", 2f),
                ("pickupClip", s.Pickup),
                ("pickupVolume", 0.9f),
                ("pickupEffectPrefab", fx.Sparkle),
                ("effectLifetime", 2f));

            buildModel(Group("Modelo", root.transform));
            return root;
        });
    }

    // ==================================================================
    // Obstáculos
    // ==================================================================

    private static void BuildObstacles(Layout l, Transform parent, Sounds s, Effects fx)
    {
        float cx = l.CenterX, gy = l.GroundY;

        Material silver = Mat("Mat_Plata", new Color(0.82f, 0.84f, 0.88f), 0.9f, 1f);
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        Material white = Mat("Mat_Blanco", Cream, 0.5f);
        Material hotPink = Mat("Mat_RosaFuerte", HotPink, 0.7f, 0f, HotPink * 0.25f);
        Material black = Mat("Mat_Negro", new Color(0.04f, 0.04f, 0.06f), 0.95f);
        Material metal = Mat("Mat_Metal", new Color(0.15f, 0.15f, 0.18f), 0.6f, 0.8f);

        // ------------------------------------------------------------------
        // 1) Esmalte de uñas derramado: quita glamour poco a poco mientras lo pisas.
        // ------------------------------------------------------------------
        GameObject polish = GetOrCreatePrefab($"{PrefabsFolder}/Obstaculos/Obs_Esmalte.prefab", () =>
        {
            GameObject root = ObstacleRoot("Obs_Esmalte", new Vector3(3.6f, 1f, 3.4f), new Vector3(0f, 0.5f, 0f));
            Wire(root.GetComponent<ObstacleDamage>(),
                ("hazardName", "Esmalte"), ("damage", 5f), ("knockbackForce", 0f), ("damageOverTime", true), ("tickInterval", 0.5f),
                ("hitClip", s.Splash), ("hitVolume", 0.6f), ("hitEffectPrefab", fx.Paint), ("effectLifetime", 1.5f));

            var polishColor = new Color(0.88f, 0.04f, 0.32f);
            Material polishMat = Mat("Mat_Esmalte", polishColor, 0.97f, 0f, polishColor * 0.12f);
            Material glass = Mat("Mat_Vidrio", new Color(0.95f, 0.6f, 0.85f), 0.95f, 0f, new Color(0.95f, 0.6f, 0.85f) * 0.2f);
            Transform t = root.transform;

            Prim(PrimitiveType.Cylinder, "Charco", t, new Vector3(0f, 0.02f, 0f), new Vector3(3.6f, 0.01f, 3.2f), polishMat);
            Prim(PrimitiveType.Cylinder, "Charco", t, new Vector3(1.1f, 0.021f, 0.7f), new Vector3(1.6f, 0.01f, 1.2f), polishMat);
            for (int i = 0; i < 6; i++)
            {
                float angle = (i * 60f + 20f) * Mathf.Deg2Rad;
                float radius = 1.85f + 0.2f * (i % 2);
                Prim(PrimitiveType.Cylinder, "Gota", t, new Vector3(Mathf.Cos(angle) * radius, 0.022f, Mathf.Sin(angle) * radius * 0.85f),
                    new Vector3(0.28f + 0.08f * (i % 3), 0.01f, 0.26f), polishMat);
            }

            // Frasco volcado con su tapa-pincel negra.
            var bottleCenter = new Vector3(1.75f, 0.17f, 1f);
            Vector3 bottleAxis = Quaternion.Euler(0f, 0f, 80f) * Vector3.up;
            Prim(PrimitiveType.Cube, "Frasco", t, bottleCenter, new Vector3(0.34f, 0.42f, 0.34f), glass, new Vector3(0f, 0f, 80f));
            Prim(PrimitiveType.Cylinder, "Tapa", t, bottleCenter + bottleAxis * 0.38f, new Vector3(0.14f, 0.17f, 0.14f), black, new Vector3(0f, 0f, 80f));
            return root;
        });

        // ------------------------------------------------------------------
        // 2) Cangrejos: caminan de lado a lado cruzando el camino.
        // ------------------------------------------------------------------
        GameObject crab = GetOrCreatePrefab($"{PrefabsFolder}/Obstaculos/Obs_Cangrejo.prefab", () =>
        {
            GameObject root = ObstacleRoot("Obs_Cangrejo", new Vector3(1.5f, 0.9f, 1.2f), new Vector3(0f, 0.45f, -0.1f));
            Wire(root.GetComponent<ObstacleDamage>(),
                ("hazardName", "Cangrejo"), ("damage", 12f), ("knockbackForce", 7f), ("damageOverTime", false),
                ("hitClip", s.Snip), ("hitVolume", 0.9f), ("hitEffectPrefab", fx.Sparkle), ("effectLifetime", 1.5f),
                ("movement", ObstacleDamage.MovementMode.IdaYVuelta), ("moveDirection", Vector3.right),
                ("moveDistance", 2.6f), ("moveSpeed", 1.5f));

            Material shell = Mat("Mat_Cangrejo", new Color(0.95f, 0.33f, 0.2f), 0.6f);
            Material eyeWhite = Mat("Mat_OjoBlanco", Color.white, 0.8f);
            Transform t = root.transform;

            Prim(PrimitiveType.Sphere, "Caparazon", t, new Vector3(0f, 0.34f, 0f), new Vector3(0.9f, 0.38f, 0.7f), shell);
            Prim(PrimitiveType.Cube, "Sonrisa", t, new Vector3(0f, 0.32f, -0.345f), new Vector3(0.18f, 0.025f, 0.02f), black);
            foreach (float side in new[] { -1f, 1f })
            {
                Prim(PrimitiveType.Cylinder, "Antena", t, new Vector3(side * 0.13f, 0.58f, -0.18f), new Vector3(0.04f, 0.09f, 0.04f), shell);
                Prim(PrimitiveType.Sphere, "Ojo", t, new Vector3(side * 0.13f, 0.69f, -0.2f), Vector3.one * 0.13f, eyeWhite);
                Prim(PrimitiveType.Sphere, "Pupila", t, new Vector3(side * 0.13f, 0.7f, -0.26f), Vector3.one * 0.06f, black);
                Prim(PrimitiveType.Cube, "Brazo", t, new Vector3(side * 0.44f, 0.36f, -0.33f), new Vector3(0.08f, 0.08f, 0.45f), shell, new Vector3(0f, -side * 38.7f, 0f));
                Prim(PrimitiveType.Sphere, "Pinza", t, new Vector3(side * 0.6f, 0.42f, -0.52f), new Vector3(0.32f, 0.22f, 0.26f), shell);
                Prim(PrimitiveType.Cube, "PuntaPinza", t, new Vector3(side * 0.62f, 0.5f, -0.66f), new Vector3(0.12f, 0.06f, 0.2f), shell);
                foreach (float z in new[] { -0.02f, 0.14f, 0.3f })
                    Prim(PrimitiveType.Cube, "Pata", t, new Vector3(side * 0.5f, 0.2f, z), new Vector3(0.42f, 0.05f, 0.05f), shell, new Vector3(0f, 0f, -side * 28f));
            }
            return root;
        });

        // ------------------------------------------------------------------
        // 3) Tijeras gigantes: giran sobre un pedestal; hay que saltarlas.
        // ------------------------------------------------------------------
        GameObject scissors = GetOrCreatePrefab($"{PrefabsFolder}/Obstaculos/Obs_Tijeras.prefab", () =>
        {
            GameObject root = ObstacleRoot("Obs_Tijeras", new Vector3(5.3f, 0.5f, 1.6f), new Vector3(0.53f, 0.64f, 0f));
            Wire(root.GetComponent<ObstacleDamage>(),
                ("hazardName", "Tijeras"), ("damage", 20f), ("knockbackForce", 10f), ("damageOverTime", false),
                ("hitClip", s.Snip), ("hitVolume", 1f), ("hitEffectPrefab", fx.Sparkle), ("effectLifetime", 1.5f),
                ("movement", ObstacleDamage.MovementMode.Rotar), ("rotationSpeed", new Vector3(0f, 95f, 0f)));

            Transform t = root.transform;
            foreach (float side in new[] { -1f, 1f })
            {
                // Hojas (lado +X), abiertas en forma de V.
                Prim(PrimitiveType.Cube, "Hoja", t, new Vector3(1.6f, 0.62f + side * 0.025f, side * 0.17f), new Vector3(3.1f, 0.05f, 0.22f), silver, new Vector3(0f, -side * 6.3f, 0f));
                // Brazos y anillos (lado -X).
                Prim(PrimitiveType.Cube, "Brazo", t, new Vector3(-0.58f, 0.62f + side * 0.025f, side * 0.16f), new Vector3(1.15f, 0.07f, 0.14f), silver, new Vector3(0f, side * 15.5f, 0f));
                Prim(PrimitiveType.Cylinder, "Anillo", t, new Vector3(-1.55f, 0.62f, side * 0.42f), new Vector3(0.95f, 0.05f, 0.7f), hotPink);
                Prim(PrimitiveType.Cylinder, "Hueco", t, new Vector3(-1.55f, 0.63f, side * 0.42f), new Vector3(0.58f, 0.06f, 0.38f), black);
            }
            Prim(PrimitiveType.Cylinder, "Tornillo", t, new Vector3(0f, 0.7f, 0f), new Vector3(0.24f, 0.06f, 0.24f), gold);
            return root;
        });

        // ------------------------------------------------------------------
        // 4) Percha con vestido: se balancea como péndulo de lado a lado.
        // ------------------------------------------------------------------
        GameObject hanger = GetOrCreatePrefab($"{PrefabsFolder}/Obstaculos/Obs_PerchaPendulo.prefab", () =>
        {
            var root = new GameObject("Obs_PerchaPendulo");
            Transform t = root.transform;

            // Estructura fija (postes dentro de los setos y barra superior).
            foreach (float side in new[] { -1f, 1f })
                Prim(PrimitiveType.Cylinder, "Poste", t, new Vector3(side * 3.95f, 2.35f, 0f), new Vector3(0.18f, 2.35f, 0.18f), gold, null, true);
            Prim(PrimitiveType.Cube, "Barra", t, new Vector3(0f, 4.7f, 0f), new Vector3(8.1f, 0.18f, 0.18f), gold);

            // Parte que se balancea (lleva el daño y el collider).
            Transform pivot = Group("Pendulo", t);
            pivot.localPosition = new Vector3(0f, 4.62f, 0f);
            var trigger = pivot.gameObject.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(1.35f, 2.4f, 0.9f);
            trigger.center = new Vector3(0f, -2.3f, 0f);
            var obstacle = pivot.gameObject.AddComponent<ObstacleDamage>();
            Wire(obstacle,
                ("hazardName", "Percha"), ("damage", 20f), ("knockbackForce", 12f), ("damageOverTime", false),
                ("hitClip", s.Hurt), ("hitVolume", 0.7f), ("hitEffectPrefab", fx.Sparkle), ("effectLifetime", 1.5f),
                ("movement", ObstacleDamage.MovementMode.Pendulo), ("swingAxis", Vector3.forward),
                ("swingAngle", 55f), ("moveSpeed", 1.8f));

            Prim(PrimitiveType.Sphere, "Gancho", pivot, Vector3.zero, Vector3.one * 0.14f, silver);
            Prim(PrimitiveType.Cylinder, "Varilla", pivot, new Vector3(0f, -0.24f, 0f), new Vector3(0.05f, 0.24f, 0.05f), silver);
            Prim(PrimitiveType.Cube, "BarraPercha", pivot, new Vector3(0f, -0.95f, 0f), new Vector3(1.25f, 0.06f, 0.06f), silver);
            foreach (float side in new[] { -1f, 1f })
                Prim(PrimitiveType.Cube, "BrazoPercha", pivot, new Vector3(side * 0.31f, -0.715f, 0f), new Vector3(0.78f, 0.06f, 0.06f), silver, new Vector3(0f, 0f, -side * 37.2f));

            // Vestido colgado con lunares.
            Prim(PrimitiveType.Cylinder, "Corpino", pivot, new Vector3(0f, -1.3f, 0f), new Vector3(0.6f, 0.3f, 0.32f), hotPink);
            Prim(PrimitiveType.Cylinder, "Cinturon", pivot, new Vector3(0f, -1.62f, 0f), new Vector3(0.62f, 0.04f, 0.34f), gold);
            var skirtCenter = new Vector3(0f, -2.55f, 0f);
            var skirtRadii = new Vector3(0.675f, 0.95f, 0.425f);
            Prim(PrimitiveType.Sphere, "Falda", pivot, skirtCenter, skirtRadii * 2f, hotPink);
            foreach (var (x, y) in new[] { (-0.3f, -2.2f), (0.25f, -2.45f), (-0.1f, -2.85f), (0.35f, -2.95f), (-0.4f, -2.7f), (0.05f, -2.1f) })
            {
                float nx = x / skirtRadii.x, ny = (y - skirtCenter.y) / skirtRadii.y;
                float z = -skirtRadii.z * Mathf.Sqrt(Mathf.Max(0f, 1f - nx * nx - ny * ny));
                Prim(PrimitiveType.Sphere, "Lunar", pivot, new Vector3(x, y, z), Vector3.one * 0.12f, white);
            }
            return root;
        });

        // ------------------------------------------------------------------
        // 5) Aspersor: se enciende y apaga; solo moja (daña) mientras echa agua.
        // ------------------------------------------------------------------
        GameObject sprinkler = GetOrCreatePrefab($"{PrefabsFolder}/Obstaculos/Obs_Aspersor.prefab", () =>
        {
            GameObject root = ObstacleRoot("Obs_Aspersor", new Vector3(4f, 2.4f, 4f), new Vector3(0f, 1.2f, 0f));
            Transform t = root.transform;

            Prim(PrimitiveType.Cylinder, "ZonaMojada", t, new Vector3(0f, 0.013f, 0f), new Vector3(4f, 0.004f, 4f), Mat("Mat_ZonaAgua", new Color(0.55f, 0.8f, 0.95f), 0.9f));
            Prim(PrimitiveType.Cylinder, "Base", t, new Vector3(0f, 0.05f, 0f), new Vector3(0.45f, 0.05f, 0.45f), metal);
            Prim(PrimitiveType.Cylinder, "Tubo", t, new Vector3(0f, 0.25f, 0f), new Vector3(0.1f, 0.2f, 0.1f), metal);
            Prim(PrimitiveType.Sphere, "Cabezal", t, new Vector3(0f, 0.48f, 0f), Vector3.one * 0.22f, silver);

            var jet = new GameObject("Chorro");
            jet.transform.SetParent(t, false);
            jet.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            jet.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            AddParticles(jet, true, 160f, 0, new Vector2(0.7f, 1f), new Vector2(5f, 6.5f), new Vector2(0.07f, 0.15f), 1.3f,
                new ParticleSystem.MinMaxGradient(new Color(0.6f, 0.85f, 1f), Color.white), ParticleSystemShapeType.Cone, 35f, false);
            jet.SetActive(false);

            Wire(root.GetComponent<ObstacleDamage>(),
                ("hazardName", "Agua"), ("damage", 12f), ("knockbackForce", 5f), ("damageOverTime", false),
                ("hitClip", s.Splash), ("hitVolume", 0.8f), ("hitEffectPrefab", fx.Water), ("effectLifetime", 1.5f),
                ("intermittent", true), ("activeDuration", 1.6f), ("inactiveDuration", 2.2f), ("activeVisual", jet));
            return root;
        });

        // ------------------------------------------------------------------
        // 6) Máquina de coser gigante: tres agujas que suben y bajan.
        // ------------------------------------------------------------------
        GameObject sewingMachine = GetOrCreatePrefab($"{PrefabsFolder}/Obstaculos/Obs_MaquinaAgujas.prefab", () =>
        {
            var root = new GameObject("Obs_MaquinaAgujas");
            Transform t = root.transform;
            Material turquoise = Mat("Mat_Turquesa", Turquoise, 0.4f);

            foreach (float side in new[] { -1f, 1f })
                Prim(PrimitiveType.Cylinder, "Columna", t, new Vector3(side * 3.95f, 1.95f, 0f), new Vector3(0.3f, 1.95f, 0.3f), white, null, true);
            Prim(PrimitiveType.Cube, "Cabezal", t, new Vector3(0f, 4.9f, 0f), new Vector3(8.3f, 2f, 0.9f), white);
            Prim(PrimitiveType.Cube, "Franja", t, new Vector3(0f, 4.2f, 0f), new Vector3(8.32f, 0.2f, 0.92f), hotPink);

            float[] xs = { -2.3f, 0f, 2.3f };
            for (int i = 0; i < xs.Length; i++)
            {
                float x = xs[i];
                Prim(PrimitiveType.Cylinder, "Carrete", t, new Vector3(x, 6.1f, 0f), new Vector3(0.36f, 0.2f, 0.36f), i % 2 == 0 ? hotPink : turquoise);
                Prim(PrimitiveType.Cylinder, "TapaCarrete", t, new Vector3(x, 6.31f, 0f), new Vector3(0.46f, 0.03f, 0.46f), gold);
                Prim(PrimitiveType.Cylinder, "TapaCarrete", t, new Vector3(x, 5.91f, 0f), new Vector3(0.46f, 0.03f, 0.46f), gold);

                Transform needle = Group("Aguja", t);
                needle.localPosition = new Vector3(x, 2.35f, 0f);
                var trigger = needle.gameObject.AddComponent<BoxCollider>();
                trigger.isTrigger = true;
                trigger.size = new Vector3(0.3f, 2.7f, 0.3f);
                var obstacle = needle.gameObject.AddComponent<ObstacleDamage>();
                Wire(obstacle,
                    ("hazardName", "Aguja"), ("damage", 15f), ("knockbackForce", 8f), ("damageOverTime", false),
                    ("hitClip", s.Snip), ("hitVolume", 0.8f), ("hitEffectPrefab", fx.Sparkle), ("effectLifetime", 1.5f),
                    ("movement", ObstacleDamage.MovementMode.IdaYVuelta), ("moveDirection", Vector3.up),
                    ("moveDistance", 0.9f), ("moveSpeed", 2.4f), ("timeOffset", i * 0.9f));

                Prim(PrimitiveType.Cylinder, "Varilla", needle, Vector3.zero, new Vector3(0.09f, 1.25f, 0.09f), silver);
                Prim(PrimitiveType.Sphere, "Punta", needle, new Vector3(0f, -1.27f, 0f), new Vector3(0.07f, 0.16f, 0.07f), silver);
                Prim(PrimitiveType.Cube, "Ojo", needle, new Vector3(0f, 1f, 0f), new Vector3(0.04f, 0.16f, 0.1f), black);
                Prim(PrimitiveType.Cube, "Prensatelas", needle, new Vector3(0f, 1.32f, 0f), new Vector3(0.22f, 0.14f, 0.22f), metal);
                Prim(PrimitiveType.Cylinder, "Barra", needle, new Vector3(0f, 1.925f, 0f), new Vector3(0.06f, 0.625f, 0.06f), metal);
            }
            return root;
        });

        // ------------------------------------------------------------------
        // Colocación en el recorrido (t = 0 inicio, t = 1 entrada a la pasarela).
        // ------------------------------------------------------------------
        // 20 obstáculos en total, separados ~3 m o más y sin tapar los coleccionables.

        // Esmalte (5): alterna lados para obligar a zigzaguear.
        foreach (var (t, x) in new[] { (0.10f, 1.6f), (0.20f, -1.6f), (0.31f, 0.8f), (0.53f, -1.6f), (0.87f, 0.3f) })
            Spawn(polish, parent, new Vector3(cx + x, gy, l.Z(t)), Random.Range(0f, 360f));

        // Cangrejos (6): cada uno con su desfase para que no crucen a la vez.
        foreach (var (t, offset) in new[] { (0.14f, 0f), (0.23f, 1.3f), (0.35f, 2f), (0.49f, 0.5f), (0.90f, 2.2f), (0.985f, 0.8f) })
        {
            GameObject instance = Spawn(crab, parent, new Vector3(cx, gy, l.Z(t)));
            Wire(instance.GetComponent<ObstacleDamage>(), ("timeOffset", offset));
        }

        // Aspersores (4): cubren medio camino; el otro lado queda libre.
        foreach (var (t, x, offset) in new[] { (0.27f, 1.5f, 0f), (0.38f, -1.5f, 1.1f), (0.80f, -1.4f, 0.5f), (0.955f, 1.4f, 1.9f) })
        {
            GameObject instance = Spawn(sprinkler, parent, new Vector3(cx + x, gy, l.Z(t)));
            Wire(instance.GetComponent<ObstacleDamage>(), ("timeOffset", offset));
        }

        // Máquinas de coser (2): la segunda con las agujas desfasadas.
        foreach (var (t, extraOffset) in new[] { (0.45f, 0f), (0.835f, 0.45f) })
        {
            GameObject instance = Spawn(sewingMachine, parent, new Vector3(cx, gy, l.Z(t)));
            ObstacleDamage[] machineNeedles = instance.GetComponentsInChildren<ObstacleDamage>();
            for (int i = 0; i < machineNeedles.Length; i++)
                Wire(machineNeedles[i], ("timeOffset", i * 0.9f + extraOffset));
        }

        // Tijeras (1) sobre su pedestal (sólido, no hace daño).
        Spawn(scissors, parent, new Vector3(cx, gy, l.Z(0.57f)));
        Prim(PrimitiveType.Cylinder, "Pedestal_Tijeras", parent, new Vector3(cx, gy + 0.3f, l.Z(0.57f)), new Vector3(0.55f, 0.3f, 0.55f), gold, null, true);

        // Perchas péndulo (2).
        foreach (var (t, offset) in new[] { (0.68f, 0f), (0.755f, 1.2f) })
        {
            GameObject instance = Spawn(hanger, parent, new Vector3(cx, gy, l.Z(t)));
            Wire(instance.GetComponentInChildren<ObstacleDamage>(), ("timeOffset", offset));
        }
    }

    private static GameObject ObstacleRoot(string name, Vector3 triggerSize, Vector3 triggerCenter)
    {
        var root = new GameObject(name);
        var trigger = root.AddComponent<BoxCollider>();
        trigger.isTrigger = true;
        trigger.size = triggerSize;
        trigger.center = triggerCenter;
        root.AddComponent<ObstacleDamage>();
        return root;
    }

    // ==================================================================
    // Pasarela, público, focos, arco final y meta
    // ==================================================================

    private static void BuildRunway(Layout l, Transform parent)
    {
        float cx = l.CenterX, gy = l.GroundY;
        float z0 = l.RunwayStartZ, z1 = l.EndZ;
        float length = z1 - z0;
        float zc = (z0 + z1) * 0.5f;

        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);

        // Escenario sólido (0.15 m de alto: el personaje lo sube sin saltar).
        Transform stage = Group("Pasarela", parent);
        Prim(PrimitiveType.Cube, "Escenario", stage, new Vector3(cx, gy + 0.075f, zc), new Vector3(6.4f, 0.15f, length), Mat("Mat_Escenario", new Color(0.96f, 0.95f, 0.98f), 0.85f), null, true);
        Prim(PrimitiveType.Cube, "AlfombraRoja", stage, new Vector3(cx, gy + 0.16f, zc), new Vector3(4.6f, 0.02f, length - 0.4f), Mat("Mat_AlfombraRoja", CarpetRed, 0.3f));
        foreach (float side in new[] { -1f, 1f })
            Prim(PrimitiveType.Cube, "BordeDorado", stage, new Vector3(cx + side * 2.35f, gy + 0.168f, zc), new Vector3(0.1f, 0.02f, length - 0.4f), gold);

        // Cordones de terciopelo y muros invisibles para no salir de la pasarela.
        Transform ropes = Group("Cordones", parent);
        Material velvet = Mat("Mat_Terciopelo", new Color(0.55f, 0.02f, 0.1f), 0.4f);
        foreach (float side in new[] { -1f, 1f })
        {
            float x = cx + side * 3.7f;
            for (float z = z0 + 0.5f; z <= z1 - 3.5f; z += 2.5f)
            {
                Prim(PrimitiveType.Cylinder, "Poste", ropes, new Vector3(x, gy + 0.5f, z), new Vector3(0.12f, 0.5f, 0.12f), gold);
                Prim(PrimitiveType.Sphere, "Remate", ropes, new Vector3(x, gy + 1.05f, z), Vector3.one * 0.16f, gold);
                if (z + 2.5f <= z1 - 3.5f)
                    Prim(PrimitiveType.Cylinder, "Cordon", ropes, new Vector3(x, gy + 0.85f, z + 1.25f), new Vector3(0.05f, 1.25f, 0.05f), velvet, new Vector3(90f, 0f, 0f));
            }

            var wall = new GameObject("MuroInvisible");
            wall.transform.SetParent(ropes, false);
            wall.transform.position = new Vector3(cx + side * 3.75f, gy + 1f, zc);
            var wallCollider = wall.AddComponent<BoxCollider>();
            wallCollider.size = new Vector3(0.3f, 2f, length);
        }

        // Público a los lados.
        Transform crowd = Group("Publico", parent);
        Material[] clothes =
        {
            Mat("Mat_Ropa_1", HotPink, 0.4f), Mat("Mat_Ropa_2", Turquoise, 0.4f), Mat("Mat_Ropa_3", Lilac, 0.4f),
            Mat("Mat_Ropa_4", Gold, 0.5f), Mat("Mat_Ropa_5", new Color(0.15f, 0.15f, 0.2f), 0.5f), Mat("Mat_Ropa_6", Cream, 0.4f)
        };
        Material[] skins =
        {
            Mat("Mat_Piel_1", new Color(0.98f, 0.82f, 0.7f), 0.3f),
            Mat("Mat_Piel_2", new Color(0.8f, 0.6f, 0.45f), 0.3f),
            Mat("Mat_Piel_3", new Color(0.5f, 0.34f, 0.24f), 0.3f)
        };
        foreach (float side in new[] { -1f, 1f })
        {
            for (float z = z0 + 1.5f; z <= z1 - 4f; z += 1.7f)
                BuildSpectator(crowd, new Vector3(cx + side * 6.2f + Random.Range(-0.3f, 0.3f), gy, z), side < 0f ? 90f : -90f, clothes, skins);
        }

        // Focos.
        Transform lights = Group("Focos", parent);
        Material metal = Mat("Mat_Metal", new Color(0.15f, 0.15f, 0.18f), 0.6f, 0.8f);
        foreach (float zFactor in new[] { 0.2f, 0.55f })
        {
            foreach (float side in new[] { -1f, 1f })
            {
                float z = z0 + length * zFactor;
                var basePos = new Vector3(cx + side * 5f, gy, z);
                Prim(PrimitiveType.Cylinder, "PosteFoco", lights, basePos + new Vector3(0f, 2.25f, 0f), new Vector3(0.12f, 2.25f, 0.12f), metal, null, true);
                Prim(PrimitiveType.Sphere, "Lampara", lights, basePos + new Vector3(0f, 4.6f, 0f), Vector3.one * 0.4f, metal);

                var lightGo = new GameObject("Foco");
                lightGo.transform.SetParent(lights, false);
                lightGo.transform.position = basePos + new Vector3(0f, 4.6f, 0f);
                lightGo.transform.rotation = Quaternion.LookRotation(new Vector3(cx, gy, z + 2f) - lightGo.transform.position);
                var spot = lightGo.AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = side < 0f ? new Color(1f, 0.6f, 0.85f) : new Color(1f, 0.95f, 0.85f);
                spot.intensity = 6f;
                spot.range = 14f;
                spot.spotAngle = 55f;
                spot.shadows = LightShadows.None;
            }
        }

        // Arco final y telón.
        float archZ = z1 - 3f;
        BuildArch(parent, "Arco_Pasarela", new Vector3(cx, gy + 0.15f, archZ), 2.9f, 4.4f, "PASARELA PRINCIPAL",
            Mat("Mat_RosaFuerte", HotPink, 0.7f, 0f, HotPink * 0.25f));

        Transform backdrop = Group("Telon", parent);
        Prim(PrimitiveType.Cube, "Telon", backdrop, new Vector3(cx, gy + 3f, z1 - 0.6f), new Vector3(8.4f, 6f, 0.3f), Mat("Mat_Telon", new Color(0.2f, 0.05f, 0.25f), 0.7f), null, true);
        Label3D("Texto", "DESFILE DE ESTRELLAS", backdrop, new Vector3(cx, gy + 4.6f, z1 - 0.78f), new Vector2(7.6f, 1.1f), Pink, 8f);
        Material star = Mat("Mat_Estrella", Gold, 0.9f, 0f, Gold * 2.5f);
        for (int i = 0; i < 14; i++)
            Prim(PrimitiveType.Sphere, "Estrella", backdrop, new Vector3(cx + Random.Range(-3.8f, 3.8f), gy + Random.Range(0.8f, 5.6f), z1 - 0.77f), Vector3.one * Random.Range(0.08f, 0.18f), star);

        // Celebración (se enciende al ganar).
        var celebration = new GameObject("Celebracion");
        celebration.transform.SetParent(parent, false);
        var confettiColors = new Gradient { mode = GradientMode.Fixed };
        confettiColors.SetKeys(
            new[] { new GradientColorKey(HotPink, 0.25f), new GradientColorKey(Gold, 0.5f), new GradientColorKey(Turquoise, 0.75f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        var confettiColor = new ParticleSystem.MinMaxGradient(confettiColors) { mode = ParticleSystemGradientMode.RandomColor };

        foreach (float side in new[] { -1f, 1f })
        {
            var confetti = new GameObject("Confeti");
            confetti.transform.SetParent(celebration.transform, false);
            confetti.transform.SetPositionAndRotation(new Vector3(cx + side * 2.9f, gy + 5.2f, archZ), Quaternion.Euler(-90f, 0f, 0f));
            AddParticles(confetti, true, 70f, 0, new Vector2(2.5f, 4f), new Vector2(7f, 11f), new Vector2(0.1f, 0.2f), 0.6f, confettiColor,
                ParticleSystemShapeType.Cone, 25f, false);

            var glow = new GameObject("LuzCelebracion");
            glow.transform.SetParent(celebration.transform, false);
            glow.transform.position = new Vector3(cx + side * 2f, gy + 3f, archZ - 2f);
            var point = glow.AddComponent<Light>();
            point.type = LightType.Point;
            point.color = side < 0f ? Pink : Gold;
            point.intensity = 4f;
            point.range = 10f;
        }
        celebration.SetActive(false);

        // Trigger de la meta, justo antes del arco.
        var goal = new GameObject("MetaTrigger");
        goal.transform.SetParent(parent, false);
        goal.transform.position = new Vector3(cx, gy, z1 - 4.5f);
        var goalTrigger = goal.AddComponent<BoxCollider>();
        goalTrigger.isTrigger = true;
        goalTrigger.size = new Vector3(6f, 3f, 1.5f);
        goalTrigger.center = new Vector3(0f, 1.5f, 0f);
        var runwayGoal = goal.AddComponent<RunwayGoal>();
        Wire(runwayGoal, ("requiredStylePoints", 0));
        SetObjectArray(runwayGoal, "activateOnVictory", celebration);
    }

    private static void BuildSpectator(Transform parent, Vector3 position, float yaw, Material[] clothes, Material[] skins)
    {
        Transform root = Group("Espectador", parent);
        root.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        Prim(PrimitiveType.Capsule, "Cuerpo", root, new Vector3(0f, 0.75f, 0f), new Vector3(0.55f, 0.75f, 0.45f), clothes[Random.Range(0, clothes.Length)]);
        Prim(PrimitiveType.Sphere, "Cabeza", root, new Vector3(0f, 1.68f, 0f), new Vector3(0.36f, 0.4f, 0.36f), skins[Random.Range(0, skins.Length)]);

        if (Random.value < 0.4f)
            Prim(PrimitiveType.Cube, "Lentes", root, new Vector3(0f, 1.72f, 0.17f), new Vector3(0.3f, 0.07f, 0.04f), Mat("Mat_Negro", new Color(0.04f, 0.04f, 0.06f), 0.95f));

        if (Random.value < 0.3f)
        {
            Material straw = Mat("Mat_Paja", new Color(0.95f, 0.85f, 0.5f), 0.2f);
            Prim(PrimitiveType.Cylinder, "Sombrero", root, new Vector3(0f, 1.86f, 0f), new Vector3(0.55f, 0.015f, 0.55f), straw);
            Prim(PrimitiveType.Cylinder, "Copa", root, new Vector3(0f, 1.94f, 0f), new Vector3(0.3f, 0.08f, 0.3f), straw);
        }
    }

    // ==================================================================
    // Jugador: vida, sonido y accesorios visuales
    // ==================================================================

    private static PlayerHealth SetupPlayer(GameObject player, Layout l, Sounds s)
    {
        player.transform.SetPositionAndRotation(new Vector3(l.CenterX, l.GroundY + 0.02f, l.StartZ - 1f), Quaternion.identity);
        if (!player.CompareTag("Player")) player.tag = "Player";

        PlayerHealth health = player.GetComponent<PlayerHealth>();
        if (health == null) health = player.AddComponent<PlayerHealth>();

        AudioSource audio = player.GetComponent<AudioSource>();
        if (audio == null) audio = player.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.spatialBlend = 0f;

        Wire(health,
            ("maxGlamour", 100f),
            ("invulnerabilityTime", 1f),
            ("fallDeathHeight", l.GroundY - 15f),
            ("audioSource", audio),
            ("hurtClip", s.Hurt),
            ("healClip", s.Heal));

        BuildAccessories(player, health);
        return health;
    }

    private static void BuildAccessories(GameObject player, PlayerHealth health)
    {
        Animator animator = player.GetComponent<Animator>();
        SkinnedMeshRenderer[] skins = Array.FindAll(player.GetComponentsInChildren<SkinnedMeshRenderer>(false), r => r.enabled);

        Transform head = FindBone(animator, skins, HumanBodyBones.Head, "head");
        Transform neck = FindBone(animator, skins, HumanBodyBones.Neck, "neck");
        Transform hips = FindBone(animator, skins, HumanBodyBones.Hips, "hips", "pelvis");
        Transform leftFoot = FindBone(animator, skins, HumanBodyBones.LeftFoot, "leftfoot", "lfoot", "footl");
        Transform rightFoot = FindBone(animator, skins, HumanBodyBones.RightFoot, "rightfoot", "rfoot", "footr");

        Bounds visual = VisualBounds(player);
        float groundY = player.transform.position.y;
        float height = visual.size.y > 0.5f ? visual.size.y : 1.8f;
        float top = visual.size.y > 0.5f ? visual.max.y : groundY + 1.8f;

        var slots = new List<(AccessoryType type, GameObject visual)>();

        if (head != null)
        {
            Vector3 hp = head.position;
            float u = Mathf.Clamp(top - hp.y, height * 0.07f, height * 0.16f); // Tamaño aproximado de la cabeza.

            GameObject crown = AccessoryRoot("Corona", new Vector3(hp.x, top - u * 0.12f, hp.z));
            BuildCrown(crown.transform, u);
            slots.Add((AccessoryType.Corona, Attach(crown, head)));

            GameObject glasses = AccessoryRoot("Lentes", hp + Vector3.up * (u * 0.45f) + Vector3.forward * (u * 0.42f));
            BuildGlasses(glasses.transform, u);
            slots.Add((AccessoryType.Lentes, Attach(glasses, head)));

            GameObject earrings = AccessoryRoot("Aretes", hp + Vector3.up * (u * 0.2f));
            BuildEarrings(earrings.transform, u, 0.44f);
            slots.Add((AccessoryType.Aretes, Attach(earrings, head)));

            Transform neckBone = neck != null ? neck : head;
            Vector3 neckPos = neck != null ? neck.position : hp - Vector3.up * (u * 0.35f);
            GameObject necklace = AccessoryRoot("Collar", neckPos - Vector3.up * (u * 0.08f));
            BuildNecklace(necklace.transform, u);
            slots.Add((AccessoryType.Collar, Attach(necklace, neckBone)));

            if (hips != null)
            {
                GameObject bag = AccessoryRoot("Bolso", hips.position + new Vector3(-height * 0.14f, -height * 0.04f, 0f));
                BuildBag(bag.transform, u * 1.3f);
                slots.Add((AccessoryType.Bolso, Attach(bag, hips)));
            }

            foreach (Transform foot in new[] { leftFoot, rightFoot })
            {
                if (foot == null) continue;
                GameObject shoe = AccessoryRoot(foot == leftFoot ? "Tacon_Izq" : "Tacon_Der", new Vector3(foot.position.x, groundY, foot.position.z));
                BuildFootShoe(shoe.transform, u, Mathf.Max(foot.position.y - groundY, 0.04f));
                slots.Add((AccessoryType.Tacones, Attach(shoe, foot)));
            }
        }
        else
        {
            Debug.LogWarning("[Nivel2Builder] No se encontró el hueso de la cabeza del personaje: se omiten los accesorios visuales.");
        }

        var serialized = new SerializedObject(health);
        SerializedProperty array = serialized.FindProperty("accessorySlots");
        array.arraySize = slots.Count;
        for (int i = 0; i < slots.Count; i++)
        {
            SerializedProperty element = array.GetArrayElementAtIndex(i);
            element.FindPropertyRelative("type").enumValueIndex = (int)slots[i].type;
            element.FindPropertyRelative("visual").objectReferenceValue = slots[i].visual;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();

        // En la escena guardada el personaje empieza sin accesorios (igual que al jugar).
        // Para acomodarlos: Nivel 2 > Mostrar accesorios del personaje.
        foreach (var (_, accessoryVisual) in slots)
        {
            if (accessoryVisual != null) accessoryVisual.SetActive(false);
        }
    }

    // ==================================================================
    // Mostrar / ocultar accesorios en el editor
    // ==================================================================

    [MenuItem("Nivel 2/Mostrar accesorios del personaje (para acomodarlos)", priority = 30)]
    public static void ShowAccessoriesMenu() => SetAccessoriesVisible(true);

    [MenuItem("Nivel 2/Ocultar accesorios del personaje", priority = 31)]
    public static void HideAccessoriesMenu() => SetAccessoriesVisible(false);

    /// <summary>
    /// Enciende o apaga los objetos Accesorio_* del jugador en nivel2 y guarda la escena.
    /// Solo afecta al editor: al pulsar Play, PlayerHealth siempre los oculta hasta recoger cada prenda.
    /// </summary>
    private static void SetAccessoriesVisible(bool visible)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Nivel 2", "Detén el modo Play antes de mostrar u ocultar los accesorios.", "OK");
            return;
        }

        if (!OpenLevelScene(out Scene scene)) return;

        GameObject player = FindPlayer(scene);
        if (player == null)
        {
            EditorUtility.DisplayDialog("Nivel 2", "No hay un jugador (tag 'Player') en la escena nivel2.", "OK");
            return;
        }

        int count = 0;
        foreach (Transform child in player.GetComponentsInChildren<Transform>(true))
        {
            if (!child.name.StartsWith(AccessoryPrefix, StringComparison.Ordinal)) continue;
            child.gameObject.SetActive(visible);
            count++;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        string message = visible
            ? $"{count} accesorios visibles para acomodarlos (al jugar se ocultan solos)"
            : $"{count} accesorios ocultos: el personaje empieza sin prendas";
        Debug.Log("[Nivel2Builder] " + message);
        if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.ShowNotification(new GUIContent(message));
    }

    private static Transform FindBone(Animator animator, SkinnedMeshRenderer[] skins, HumanBodyBones bone, params string[] keywords)
    {
        if (animator != null && animator.avatar != null && animator.avatar.isValid && animator.isHuman)
        {
            Transform t = animator.GetBoneTransform(bone);
            if (t != null) return t;
        }

        // Plan B: buscar por nombre entre los huesos de la malla visible.
        foreach (SkinnedMeshRenderer skin in skins)
        {
            foreach (Transform b in skin.bones)
            {
                if (b == null) continue;
                string n = b.name.ToLowerInvariant().Replace("_", "").Replace(" ", "").Replace(":", "").Replace(".", "");
                foreach (string keyword in keywords)
                {
                    if (n.EndsWith(keyword, StringComparison.Ordinal)) return b;
                }
            }
        }
        return null;
    }

    private static GameObject AccessoryRoot(string name, Vector3 worldPosition)
    {
        var go = new GameObject(AccessoryPrefix + name);
        go.transform.SetPositionAndRotation(worldPosition, Quaternion.identity);
        return go;
    }

    /// <summary>Emparenta el accesorio al hueso conservando su posición/tamaño en el mundo.</summary>
    private static GameObject Attach(GameObject accessory, Transform bone)
    {
        accessory.transform.SetParent(bone, true);
        return accessory;
    }

    // ==================================================================
    // Modelos de prendas (hechos con primitivas; u = unidad de tamaño)
    // ==================================================================

    private static void BuildCrown(Transform root, float u)
    {
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        Material gem = Mat("Mat_GemaRosa", HotPink, 0.95f, 0f, HotPink * 0.6f);
        Prim(PrimitiveType.Cylinder, "Base", root, Vector3.zero, new Vector3(0.8f * u, 0.09f * u, 0.8f * u), gold);
        for (int i = 0; i < 6; i++)
        {
            float yaw = i * 60f;
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Prim(PrimitiveType.Cube, "Pico", root, dir * (0.36f * u) + Vector3.up * (0.16f * u), new Vector3(0.1f * u, 0.22f * u, 0.03f * u), gold, new Vector3(0f, yaw, 0f));
            Prim(PrimitiveType.Sphere, "Gema", root, dir * (0.36f * u) + Vector3.up * (0.29f * u), Vector3.one * (0.07f * u), gem);
        }
        Prim(PrimitiveType.Sphere, "GemaFrontal", root, new Vector3(0f, 0.02f * u, 0.4f * u), Vector3.one * (0.12f * u), gem);
    }

    private static void BuildGlasses(Transform root, float u)
    {
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        Material lens = Mat("Mat_Negro", new Color(0.04f, 0.04f, 0.06f), 0.95f);
        foreach (float side in new[] { -1f, 1f })
        {
            Prim(PrimitiveType.Cylinder, "Marco", root, new Vector3(side * 0.18f * u, 0f, 0f), new Vector3(0.32f * u, 0.01f * u, 0.32f * u), gold, new Vector3(90f, 0f, 0f));
            Prim(PrimitiveType.Cylinder, "Cristal", root, new Vector3(side * 0.18f * u, 0f, 0.012f * u), new Vector3(0.27f * u, 0.012f * u, 0.27f * u), lens, new Vector3(90f, 0f, 0f));
            Prim(PrimitiveType.Cube, "Patilla", root, new Vector3(side * 0.34f * u, 0.03f * u, -0.22f * u), new Vector3(0.025f * u, 0.025f * u, 0.44f * u), gold);
        }
        Prim(PrimitiveType.Cube, "Puente", root, new Vector3(0f, 0.04f * u, 0f), new Vector3(0.1f * u, 0.03f * u, 0.03f * u), gold);
    }

    private static void BuildEarrings(Transform root, float u, float spread)
    {
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        Material gem = Mat("Mat_GemaRosa", HotPink, 0.95f, 0f, HotPink * 0.6f);
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * spread * u;
            Prim(PrimitiveType.Sphere, "Broche", root, new Vector3(x, 0f, 0f), Vector3.one * (0.07f * u), gold);
            Prim(PrimitiveType.Cylinder, "Cadena", root, new Vector3(x, -0.06f * u, 0f), new Vector3(0.015f * u, 0.04f * u, 0.015f * u), gold);
            Prim(PrimitiveType.Sphere, "Gota", root, new Vector3(x, -0.13f * u, 0f), new Vector3(0.09f * u, 0.11f * u, 0.09f * u), gem);
        }
    }

    private static void BuildNecklace(Transform root, float u)
    {
        Material pearl = Mat("Mat_Perla", Cream, 0.9f, 0f, Cream * 0.1f);
        Material gem = Mat("Mat_GemaRosa", HotPink, 0.95f, 0f, HotPink * 0.6f);
        const int count = 14;
        float radius = 0.42f * u;
        for (int i = 0; i < count; i++)
        {
            float angle = i * Mathf.PI * 2f / count;
            float front = (Mathf.Cos(angle) + 1f) * 0.5f; // 1 al frente, 0 atrás.
            Prim(PrimitiveType.Sphere, "Perla", root, new Vector3(Mathf.Sin(angle) * radius, -front * 0.1f * u, Mathf.Cos(angle) * radius), Vector3.one * (0.09f * u), pearl);
        }
        Prim(PrimitiveType.Sphere, "Dije", root, new Vector3(0f, -0.2f * u, radius * 1.02f), Vector3.one * (0.15f * u), gem);
    }

    private static void BuildBag(Transform root, float u)
    {
        Material pink = Mat("Mat_RosaFuerte", HotPink, 0.7f, 0f, HotPink * 0.25f);
        Material soft = Mat("Mat_Rosa", Pink, 0.6f, 0f, Pink * 0.15f);
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        Prim(PrimitiveType.Cube, "Cuerpo", root, Vector3.zero, new Vector3(0.55f * u, 0.45f * u, 0.22f * u), pink);
        Prim(PrimitiveType.Cube, "Solapa", root, new Vector3(0f, 0.14f * u, 0.005f * u), new Vector3(0.57f * u, 0.2f * u, 0.24f * u), soft);
        Prim(PrimitiveType.Sphere, "Broche", root, new Vector3(0f, 0.05f * u, 0.125f * u), Vector3.one * (0.07f * u), gold);
        foreach (float side in new[] { -1f, 1f })
            Prim(PrimitiveType.Cube, "Asa", root, new Vector3(side * 0.18f * u, 0.36f * u, 0f), new Vector3(0.04f * u, 0.25f * u, 0.04f * u), gold);
        Prim(PrimitiveType.Cube, "AsaSuperior", root, new Vector3(0f, 0.48f * u, 0f), new Vector3(0.4f * u, 0.04f * u, 0.04f * u), gold);
    }

    private static void BuildHeelsDisplay(Transform root, float u)
    {
        Material red = Mat("Mat_Rojo", new Color(0.85f, 0.05f, 0.15f), 0.9f);
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * 0.2f * u;
            Prim(PrimitiveType.Cube, "Suela", root, new Vector3(x, 0.05f * u, 0.05f * u), new Vector3(0.26f * u, 0.05f * u, 0.8f * u), red, new Vector3(-18f, 0f, 0f));
            Prim(PrimitiveType.Cube, "Punta", root, new Vector3(x, -0.04f * u, 0.36f * u), new Vector3(0.28f * u, 0.14f * u, 0.28f * u), red);
            Prim(PrimitiveType.Cube, "Tacon", root, new Vector3(x, -0.1f * u, -0.3f * u), new Vector3(0.06f * u, 0.4f * u, 0.06f * u), gold);
        }
    }

    private static void BuildFootShoe(Transform root, float u, float heelHeight)
    {
        Material red = Mat("Mat_Rojo", new Color(0.85f, 0.05f, 0.15f), 0.9f);
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        Prim(PrimitiveType.Cube, "Suela", root, new Vector3(0f, 0.04f * u, 0.3f * u), new Vector3(0.44f * u, 0.08f * u, 1.0f * u), red);
        Prim(PrimitiveType.Cube, "Tacon", root, new Vector3(0f, heelHeight * 0.5f, -0.12f * u), new Vector3(0.12f * u, heelHeight, 0.12f * u), gold);
        Prim(PrimitiveType.Cylinder, "Correa", root, new Vector3(0f, heelHeight + 0.02f * u, 0f), new Vector3(0.46f * u, 0.03f * u, 0.46f * u), red);
    }

    private static void BuildHat(Transform root, float u)
    {
        Material straw = Mat("Mat_Paja", new Color(0.95f, 0.85f, 0.5f), 0.2f);
        Material pink = Mat("Mat_RosaFuerte", HotPink, 0.7f, 0f, HotPink * 0.25f);
        Prim(PrimitiveType.Cylinder, "Ala", root, Vector3.zero, new Vector3(1f * u, 0.015f * u, 1f * u), straw);
        Prim(PrimitiveType.Cylinder, "Copa", root, new Vector3(0f, 0.16f * u, 0f), new Vector3(0.5f * u, 0.16f * u, 0.5f * u), straw);
        Prim(PrimitiveType.Cylinder, "Cinta", root, new Vector3(0f, 0.06f * u, 0f), new Vector3(0.51f * u, 0.04f * u, 0.51f * u), pink);
        Prim(PrimitiveType.Sphere, "Flor", root, new Vector3(0.25f * u, 0.1f * u, 0.12f * u), Vector3.one * (0.12f * u), pink);
    }

    private static void BuildDress(Transform root, float u)
    {
        Material pink = Mat("Mat_RosaFuerte", HotPink, 0.7f, 0f, HotPink * 0.25f);
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        Prim(PrimitiveType.Cylinder, "Corpino", root, new Vector3(0f, 0.25f * u, 0f), new Vector3(0.32f * u, 0.18f * u, 0.22f * u), pink);
        Prim(PrimitiveType.Cylinder, "Cinturon", root, new Vector3(0f, 0.07f * u, 0f), new Vector3(0.34f * u, 0.03f * u, 0.24f * u), gold);
        Prim(PrimitiveType.Sphere, "Falda", root, new Vector3(0f, -0.22f * u, 0f), new Vector3(0.75f * u, 0.55f * u, 0.6f * u), pink);
        foreach (float side in new[] { -1f, 1f })
            Prim(PrimitiveType.Cube, "Tirante", root, new Vector3(side * 0.1f * u, 0.47f * u, 0f), new Vector3(0.03f * u, 0.12f * u, 0.03f * u), gold);
    }

    private static void BuildPerfume(Transform root, float u)
    {
        Material glass = Mat("Mat_Vidrio", new Color(0.95f, 0.6f, 0.85f), 0.95f, 0f, new Color(0.95f, 0.6f, 0.85f) * 0.2f);
        Material gold = Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f);
        Material pink = Mat("Mat_RosaFuerte", HotPink, 0.7f, 0f, HotPink * 0.25f);
        Prim(PrimitiveType.Cube, "Frasco", root, Vector3.zero, new Vector3(0.32f * u, 0.4f * u, 0.18f * u), glass);
        Prim(PrimitiveType.Cube, "Etiqueta", root, new Vector3(0f, 0f, 0.092f * u), new Vector3(0.2f * u, 0.12f * u, 0.005f * u), gold);
        Prim(PrimitiveType.Cylinder, "Cuello", root, new Vector3(0f, 0.25f * u, 0f), new Vector3(0.08f * u, 0.05f * u, 0.08f * u), gold);
        Prim(PrimitiveType.Cube, "Tapa", root, new Vector3(0f, 0.33f * u, 0f), new Vector3(0.14f * u, 0.1f * u, 0.14f * u), gold);
        Prim(PrimitiveType.Sphere, "Perilla", root, new Vector3(0.14f * u, 0.33f * u, 0f), Vector3.one * (0.12f * u), pink);
    }

    // ==================================================================
    // Prefabs de ambientación
    // ==================================================================

    private static GameObject HedgePrefab() => GetOrCreatePrefab($"{PrefabsFolder}/Ambientacion/Seto.prefab", () =>
    {
        var root = new GameObject("Seto");
        var box = root.AddComponent<BoxCollider>();
        box.size = new Vector3(0.8f, 1.4f, 4f);
        box.center = new Vector3(0f, 0.7f, 0f);
        Prim(PrimitiveType.Cube, "Arbusto", root.transform, new Vector3(0f, 0.7f, 0f), new Vector3(0.8f, 1.4f, 4f), Mat("Mat_Seto", new Color(0.18f, 0.5f, 0.22f), 0.2f));
        Material top = Mat("Mat_SetoClaro", new Color(0.26f, 0.6f, 0.28f), 0.2f);
        for (int i = 0; i < 4; i++)
            Prim(PrimitiveType.Sphere, "Copa", root.transform, new Vector3(0f, 1.4f, -1.5f + i), new Vector3(0.95f, 0.5f, 1.15f), top);
        return root;
    });

    private static GameObject LampPrefab() => GetOrCreatePrefab($"{PrefabsFolder}/Ambientacion/Farol.prefab", () =>
    {
        var root = new GameObject("Farol");
        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.radius = 0.15f;
        capsule.height = 3.4f;
        capsule.center = new Vector3(0f, 1.7f, 0f);
        Material metal = Mat("Mat_Metal", new Color(0.15f, 0.15f, 0.18f), 0.6f, 0.8f);
        Prim(PrimitiveType.Cube, "Base", root.transform, new Vector3(0f, 0.1f, 0f), new Vector3(0.35f, 0.2f, 0.35f), metal);
        Prim(PrimitiveType.Cylinder, "Poste", root.transform, new Vector3(0f, 1.6f, 0f), new Vector3(0.1f, 1.5f, 0.1f), metal);
        Prim(PrimitiveType.Sphere, "Lampara", root.transform, new Vector3(0f, 3.25f, 0f), Vector3.one * 0.45f, Mat("Mat_Farol", new Color(1f, 0.92f, 0.65f), 0.5f, 0f, new Color(1f, 0.8f, 0.5f) * 1.6f));
        Prim(PrimitiveType.Cylinder, "Tapa", root.transform, new Vector3(0f, 3.5f, 0f), new Vector3(0.5f, 0.04f, 0.5f), metal);
        return root;
    });

    private static GameObject PalmPrefab() => GetOrCreatePrefab($"{PrefabsFolder}/Ambientacion/Palmera.prefab", () =>
    {
        var root = new GameObject("Palmera");
        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.radius = 0.25f;
        capsule.height = 4.5f;
        capsule.center = new Vector3(0f, 2.25f, 0f);

        Material bark = Mat("Mat_Tronco", Bark, 0.1f);
        Material leaf = Mat("Mat_Hoja", Leaf, 0.25f);
        Material coconut = Mat("Mat_Coco", new Color(0.4f, 0.26f, 0.12f), 0.3f);

        Vector3 top = Vector3.zero;
        for (int i = 0; i < 5; i++)
        {
            float x = 0.035f * i * i;
            float y = 0.48f + i * 0.92f;
            float thickness = 0.34f - i * 0.025f;
            Prim(PrimitiveType.Cylinder, "Tronco", root.transform, new Vector3(x, y, 0f), new Vector3(thickness, 0.5f, thickness), bark, new Vector3(0f, 0f, -i * 4f));
            top = new Vector3(x + 0.08f, y + 0.5f, 0f);
        }

        for (int k = 0; k < 7; k++)
        {
            float yaw = k * 360f / 7f;
            Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Prim(PrimitiveType.Sphere, "Hoja", root.transform, top + dir * 1.1f - Vector3.up * 0.25f, new Vector3(0.55f, 0.07f, 2.4f), leaf, new Vector3(18f, yaw, 0f));
        }

        for (int c = 0; c < 3; c++)
        {
            Vector3 dir = Quaternion.Euler(0f, c * 120f, 0f) * Vector3.forward;
            Prim(PrimitiveType.Sphere, "Coco", root.transform, top + dir * 0.18f - Vector3.up * 0.2f, Vector3.one * 0.22f, coconut);
        }
        return root;
    });

    private static GameObject GardenTreePrefab() => GetOrCreatePrefab($"{PrefabsFolder}/Ambientacion/ArbolJardin.prefab", () =>
    {
        var root = new GameObject("ArbolJardin");
        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.radius = 0.3f;
        capsule.height = 2.4f;
        capsule.center = new Vector3(0f, 1.2f, 0f);
        Material leaf = Mat("Mat_Hoja", Leaf, 0.25f);
        Material dark = Mat("Mat_HojaOscura", DarkLeaf, 0.25f);
        Prim(PrimitiveType.Cylinder, "Tronco", root.transform, new Vector3(0f, 1.1f, 0f), new Vector3(0.35f, 1.1f, 0.35f), Mat("Mat_Tronco", Bark, 0.1f));
        Prim(PrimitiveType.Sphere, "Copa", root.transform, new Vector3(0f, 3f, 0f), Vector3.one * 2.6f, leaf);
        Prim(PrimitiveType.Sphere, "Copa", root.transform, new Vector3(0.8f, 2.6f, 0.3f), Vector3.one * 1.8f, dark);
        Prim(PrimitiveType.Sphere, "Copa", root.transform, new Vector3(-0.7f, 3.4f, -0.3f), Vector3.one * 1.6f, leaf);
        return root;
    });

    private static GameObject RockPrefab() => GetOrCreatePrefab($"{PrefabsFolder}/Ambientacion/Roca.prefab", () =>
    {
        var root = new GameObject("Roca");
        Material stone = Mat("Mat_Roca", new Color(0.55f, 0.55f, 0.58f), 0.15f);
        GameObject main = Prim(PrimitiveType.Sphere, "Piedra", root.transform, new Vector3(0f, 0.25f, 0f), new Vector3(1.4f, 0.8f, 1.1f), stone, new Vector3(0f, 0f, 8f));
        var meshCollider = main.AddComponent<MeshCollider>();
        meshCollider.sharedMesh = main.GetComponent<MeshFilter>().sharedMesh;
        meshCollider.convex = true;
        Prim(PrimitiveType.Sphere, "Piedra", root.transform, new Vector3(0.65f, 0.12f, 0.35f), new Vector3(0.6f, 0.45f, 0.5f), stone);
        return root;
    });

    private static GameObject BushPrefab() => GetOrCreatePrefab($"{PrefabsFolder}/Ambientacion/Arbusto.prefab", () =>
    {
        var root = new GameObject("Arbusto");
        Material leaf = Mat("Mat_Hoja", Leaf, 0.25f);
        Material dark = Mat("Mat_HojaOscura", DarkLeaf, 0.25f);
        Prim(PrimitiveType.Sphere, "Hojas", root.transform, new Vector3(0f, 0.4f, 0f), new Vector3(1.2f, 0.9f, 1.2f), leaf);
        Prim(PrimitiveType.Sphere, "Hojas", root.transform, new Vector3(0.6f, 0.35f, 0.2f), new Vector3(0.9f, 0.7f, 0.9f), dark);
        Prim(PrimitiveType.Sphere, "Hojas", root.transform, new Vector3(-0.5f, 0.3f, -0.2f), new Vector3(0.8f, 0.6f, 0.8f), leaf);
        return root;
    });

    private static GameObject FlowersPrefab(string name, Material petals) => GetOrCreatePrefab($"{PrefabsFolder}/Ambientacion/{name}.prefab", () =>
    {
        var root = new GameObject(name);
        Material stem = Mat("Mat_Tallo", new Color(0.3f, 0.65f, 0.25f), 0.2f);
        Material center = Mat("Mat_FlorAmarilla", new Color(1f, 0.88f, 0.3f), 0.4f);
        var rng = new System.Random(name.Length * 31);
        for (int i = 0; i < 6; i++)
        {
            var offset = new Vector3((float)(rng.NextDouble() - 0.5) * 1.2f, 0f, (float)(rng.NextDouble() - 0.5) * 1.2f);
            float height = 0.35f + (float)rng.NextDouble() * 0.2f;
            Prim(PrimitiveType.Cylinder, "Tallo", root.transform, offset + Vector3.up * (height * 0.5f), new Vector3(0.04f, height * 0.5f, 0.04f), stem);
            Prim(PrimitiveType.Sphere, "Flor", root.transform, offset + Vector3.up * height, new Vector3(0.22f, 0.12f, 0.22f), petals);
            Prim(PrimitiveType.Sphere, "Centro", root.transform, offset + Vector3.up * (height + 0.05f), Vector3.one * 0.07f, center);
        }
        return root;
    });

    private static GameObject UmbrellaPrefab(string name, Material canopy, Material towel) => GetOrCreatePrefab($"{PrefabsFolder}/Ambientacion/{name}.prefab", () =>
    {
        var root = new GameObject(name);
        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.radius = 0.1f;
        capsule.height = 2.6f;
        capsule.center = new Vector3(0f, 1.3f, 0f);
        Material white = Mat("Mat_Blanco", Cream, 0.5f);
        Prim(PrimitiveType.Cylinder, "Palo", root.transform, new Vector3(0f, 1.3f, 0f), new Vector3(0.08f, 1.3f, 0.08f), white);
        Prim(PrimitiveType.Sphere, "Lona", root.transform, new Vector3(0f, 2.55f, 0f), new Vector3(2.8f, 0.55f, 2.8f), canopy);
        Prim(PrimitiveType.Sphere, "Punta", root.transform, new Vector3(0f, 2.85f, 0f), Vector3.one * 0.15f, white);
        Prim(PrimitiveType.Cube, "Toalla", root.transform, new Vector3(1.2f, 0.01f, 0.4f), new Vector3(0.9f, 0.02f, 1.8f), towel);
        Prim(PrimitiveType.Sphere, "Pelota", root.transform, new Vector3(-1f, 0.2f, 0.8f), Vector3.one * 0.4f, Mat("Mat_Dorado", Gold, 0.8f, 0.9f, Gold * 0.25f));
        return root;
    });

    // ==================================================================
    // Cámara (Cinemachine)
    // ==================================================================

    private static void SetupCamera(Scene scene, GameObject player, Transform systems)
    {
        Transform cameraRoot = FindChildRecursive(player.transform, "PlayerCameraRoot");
        if (cameraRoot == null) cameraRoot = player.transform;

        Camera mainCamera = null;
        CinemachineCamera userCamera = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (Array.IndexOf(GeneratedRoots, root.name) >= 0) continue;
            foreach (Camera cam in root.GetComponentsInChildren<Camera>(true))
            {
                if (cam.CompareTag("MainCamera")) mainCamera = cam;
            }
            CinemachineCamera found = root.GetComponentInChildren<CinemachineCamera>(true);
            if (found != null) userCamera = found;
        }

        if (mainCamera == null)
        {
            var cameraGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            cameraGo.tag = "MainCamera";
            mainCamera = cameraGo.GetComponent<Camera>();
        }

        if (mainCamera.GetComponent<CinemachineBrain>() == null) mainCamera.gameObject.AddComponent<CinemachineBrain>();

        CinemachineCamera followCamera = userCamera;
        if (followCamera == null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FollowCameraPrefabPath);
            GameObject cameraGo;
            if (prefab != null)
            {
                cameraGo = (GameObject)PrefabUtility.InstantiatePrefab(prefab, systems);
            }
            else
            {
                cameraGo = new GameObject("PlayerFollowCamera", typeof(CinemachineCamera), typeof(CinemachineThirdPersonFollow));
                cameraGo.transform.SetParent(systems, false);
            }

            cameraGo.transform.position = cameraRoot.position + new Vector3(0f, 0.5f, -4f);
            followCamera = cameraGo.GetComponent<CinemachineCamera>();
        }

        var serialized = new SerializedObject(followCamera);
        SerializedProperty target = serialized.FindProperty("Target.TrackingTarget");
        if (target != null && target.objectReferenceValue == null)
        {
            target.objectReferenceValue = cameraRoot;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    // ==================================================================
    // GameManager, EventSystem e interfaz (Canvas + TextMeshPro)
    // ==================================================================

    private static GameManager BuildSystemsAndUI(Transform systems, PlayerHealth health, Sounds s)
    {
        // --- GameManager
        var managerGo = new GameObject("GameManager");
        managerGo.transform.SetParent(systems, false);
        var managerAudio = managerGo.AddComponent<AudioSource>();
        managerAudio.playOnAwake = false;
        managerAudio.spatialBlend = 0f;
        var gameManager = managerGo.AddComponent<GameManager>();

        // --- EventSystem (Input System nuevo)
        if (!SceneHasComponent<EventSystem>(systems.gameObject.scene))
        {
            var eventSystemGo = new GameObject("EventSystem", typeof(EventSystem));
            eventSystemGo.transform.SetParent(systems, false);
            var module = eventSystemGo.AddComponent<InputSystemUIInputModule>();
            if (module.actionsAsset == null) module.AssignDefaultActions();
        }

        // --- Canvas
        var canvasGo = new GameObject(RootUI, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.layer = 5;
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        Transform canvasRoot = canvasGo.transform;

        var panelColor = new Color(0.12f, 0.04f, 0.14f, 0.65f);
        var topLeft = new Vector2(0f, 1f);

        // --- HUD
        RectTransform hud = NewRect("HUD", canvasRoot);
        Stretch(hud);

        RectTransform glamourPanel = NewRect("PanelGlamour", hud);
        Place(glamourPanel, topLeft, topLeft, new Vector2(30f, -30f), new Vector2(560f, 130f));
        AddImage(glamourPanel, panelColor);

        RectTransform glamourLabel = NewRect("GlamourText", glamourPanel);
        Place(glamourLabel, topLeft, topLeft, new Vector2(24f, -12f), new Vector2(512f, 50f));
        TextMeshProUGUI glamourText = AddText(glamourLabel, "Glamour: 100/100", 34f, Color.white, TextAlignmentOptions.Left);

        RectTransform bar = NewRect("GlamourBar", glamourPanel);
        Place(bar, topLeft, topLeft, new Vector2(24f, -74f), new Vector2(512f, 34f));
        RectTransform barBackground = NewRect("Fondo", bar);
        Stretch(barBackground);
        Image barBackgroundImage = AddImage(barBackground, new Color(0.25f, 0.1f, 0.22f, 1f));
        RectTransform fillArea = NewRect("Fill Area", bar);
        Stretch(fillArea, 4f);
        RectTransform fill = NewRect("Fill", fillArea);
        Stretch(fill);
        Image fillImage = AddImage(fill, Pink);
        var slider = bar.gameObject.AddComponent<Slider>();
        slider.transition = Selectable.Transition.None;
        slider.targetGraphic = barBackgroundImage;
        slider.fillRect = fill;
        slider.handleRect = null;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = 0f;
        slider.maxValue = 100f;
        slider.value = 100f;
        slider.interactable = false;
        Navigation noNavigation = slider.navigation;
        noNavigation.mode = Navigation.Mode.None;
        slider.navigation = noNavigation;

        var topRight = new Vector2(1f, 1f);
        RectTransform stylePanel = NewRect("PanelEstilo", hud);
        Place(stylePanel, topRight, topRight, new Vector2(-30f, -30f), new Vector2(380f, 130f));
        AddImage(stylePanel, panelColor);
        RectTransform styleLabel = NewRect("StyleText", stylePanel);
        Place(styleLabel, topLeft, topLeft, new Vector2(24f, -12f), new Vector2(332f, 58f));
        TextMeshProUGUI styleText = AddText(styleLabel, "Estilo: 0", 42f, Gold, TextAlignmentOptions.Left);
        RectTransform itemsLabel = NewRect("ItemsText", stylePanel);
        Place(itemsLabel, topLeft, topLeft, new Vector2(24f, -74f), new Vector2(332f, 42f));
        TextMeshProUGUI itemsText = AddText(itemsLabel, "Prendas: 0/0", 30f, Color.white, TextAlignmentOptions.Left);

        var topCenter = new Vector2(0.5f, 1f);
        RectTransform messageRect = NewRect("MessageText", hud);
        Place(messageRect, topCenter, topCenter, new Vector2(0f, -190f), new Vector2(1400f, 90f));
        TextMeshProUGUI messageText = AddText(messageRect, "", 50f, new Color(1f, 0.88f, 0.96f), TextAlignmentOptions.Center);

        var bottomLeft = new Vector2(0f, 0f);
        RectTransform hintRect = NewRect("HintText", hud);
        Place(hintRect, bottomLeft, bottomLeft, new Vector2(30f, 24f), new Vector2(1200f, 80f));
        AddText(hintRect, "WASD: moverse   Shift: correr   Espacio: saltar   Ratón: cámara\nObjetivo: recoge prendas y llega con glamour a la PASARELA",
            24f, new Color(1f, 1f, 1f, 0.8f), TextAlignmentOptions.BottomLeft, FontStyles.Normal);

        // --- Destello de daño
        RectTransform flashRect = NewRect("DamageFlash", canvasRoot);
        Stretch(flashRect);
        Image flash = AddImage(flashRect, new Color(1f, 0.15f, 0.4f, 0f), false);
        flash.raycastTarget = false;

        // --- Panel Game Over
        GameObject gameOverPanel = BuildEndPanel(canvasRoot, "GameOverPanel", new Vector2(900f, 640f), "¡OUTFIT ARRUINADO!", new Color(1f, 0.4f, 0.55f), out RectTransform gameOverCard);
        RectTransform gameOverStatsRect = NewRect("GameOverStats", gameOverCard);
        Place(gameOverStatsRect, topCenter, topCenter, new Vector2(0f, -170f), new Vector2(800f, 260f));
        TextMeshProUGUI gameOverStats = AddText(gameOverStatsRect, "", 38f, Color.white, TextAlignmentOptions.Center, FontStyles.Normal);
        AddButton(gameOverCard, "BtnReintentar", "Reintentar", HotPink, new Vector2(-180f, 60f), new Vector2(320f, 90f), gameManager.RestartLevel);
        AddButton(gameOverCard, "BtnMenu", "Menú", new Color(0.45f, 0.25f, 0.6f), new Vector2(180f, 60f), new Vector2(320f, 90f), gameManager.LoadMenu);

        // --- Panel Victoria
        GameObject victoryPanel = BuildEndPanel(canvasRoot, "VictoryPanel", new Vector2(980f, 800f), "¡NIVEL COMPLETADO!", Gold, out RectTransform victoryCard);
        RectTransform rankRect = NewRect("VictoryRank", victoryCard);
        Place(rankRect, topCenter, topCenter, new Vector2(0f, -150f), new Vector2(900f, 130f));
        TextMeshProUGUI victoryRank = AddText(rankRect, "", 48f, Pink, TextAlignmentOptions.Center);
        RectTransform victoryStatsRect = NewRect("VictoryStats", victoryCard);
        Place(victoryStatsRect, topCenter, topCenter, new Vector2(0f, -290f), new Vector2(860f, 330f));
        TextMeshProUGUI victoryStats = AddText(victoryStatsRect, "", 36f, Color.white, TextAlignmentOptions.Center, FontStyles.Normal);
        AddButton(victoryCard, "BtnContinuar", "Continuar", HotPink, new Vector2(-310f, 60f), new Vector2(280f, 90f), gameManager.LoadNextLevel);
        AddButton(victoryCard, "BtnRepetir", "Repetir", new Color(0.85f, 0.55f, 0.15f), new Vector2(0f, 60f), new Vector2(280f, 90f), gameManager.RestartLevel);
        AddButton(victoryCard, "BtnMenu", "Menú", new Color(0.45f, 0.25f, 0.6f), new Vector2(310f, 60f), new Vector2(280f, 90f), gameManager.LoadMenu);

        gameOverPanel.SetActive(false);
        victoryPanel.SetActive(false);

        // --- Conectar todo en el GameManager
        Wire(gameManager,
            ("player", health),
            ("glamourSlider", slider),
            ("glamourFill", fillImage),
            ("glamourText", glamourText),
            ("styleText", styleText),
            ("itemsText", itemsText),
            ("messageText", messageText),
            ("damageFlash", flash),
            ("hudPanel", hud.gameObject),
            ("gameOverPanel", gameOverPanel),
            ("gameOverStatsText", gameOverStats),
            ("victoryPanel", victoryPanel),
            ("victoryStatsText", victoryStats),
            ("victoryRankText", victoryRank),
            ("menuSceneName", "menu"),
            ("nextSceneName", ""),
            ("sfxSource", managerAudio),
            ("victoryClip", s.Victory),
            ("gameOverClip", s.GameOver));

        return gameManager;
    }

    private static GameObject BuildEndPanel(Transform canvas, string name, Vector2 cardSize, string title, Color titleColor, out RectTransform card)
    {
        RectTransform panel = NewRect(name, canvas);
        Stretch(panel);
        AddImage(panel, new Color(0.04f, 0f, 0.05f, 0.75f), false);

        var center = new Vector2(0.5f, 0.5f);
        card = NewRect("Tarjeta", panel);
        Place(card, center, center, Vector2.zero, cardSize);
        AddImage(card, new Color(0.22f, 0.06f, 0.2f, 0.96f));

        var topCenter = new Vector2(0.5f, 1f);
        RectTransform titleRect = NewRect("Titulo", card);
        Place(titleRect, topCenter, topCenter, new Vector2(0f, -36f), new Vector2(cardSize.x - 60f, 100f));
        AddText(titleRect, title, 72f, titleColor, TextAlignmentOptions.Center);
        return panel.gameObject;
    }

    // ==================================================================
    // Sonidos (generados por código como .wav)
    // ==================================================================

    private enum Wave
    {
        Sine,
        Square,
        Triangle,
        Noise
    }

    private readonly struct Note
    {
        public readonly float Start, Duration, FreqFrom, FreqTo, Volume, Decay;
        public readonly Wave Wave;

        public Note(float start, float duration, float freqFrom, float freqTo, float volume, Wave wave, float decay)
        {
            Start = start;
            Duration = duration;
            FreqFrom = freqFrom;
            FreqTo = freqTo;
            Volume = volume;
            Wave = wave;
            Decay = decay;
        }
    }

    private const int SampleRate = 44100;

    private static Sounds CreateSounds()
    {
        return new Sounds
        {
            Pickup = Clip("sfx_recoger", () => Render(0.6f,
                new Note(0.00f, 0.14f, 1046.5f, 1046.5f, 0.35f, Wave.Sine, 2f),
                new Note(0.07f, 0.14f, 1318.5f, 1318.5f, 0.35f, Wave.Sine, 2f),
                new Note(0.14f, 0.16f, 1568f, 1568f, 0.35f, Wave.Sine, 2f),
                new Note(0.21f, 0.35f, 2093f, 2093f, 0.3f, Wave.Sine, 1.5f),
                new Note(0.21f, 0.35f, 1046.5f, 1046.5f, 0.12f, Wave.Triangle, 1.5f))),
            Heal = Clip("sfx_curar", () => Render(0.5f,
                new Note(0f, 0.45f, 523f, 1046f, 0.35f, Wave.Sine, 1f),
                new Note(0.05f, 0.4f, 784f, 1568f, 0.18f, Wave.Triangle, 1f))),
            Hurt = Clip("sfx_dano", () => Render(0.35f,
                new Note(0f, 0.3f, 330f, 110f, 0.3f, Wave.Square, 1.5f),
                new Note(0f, 0.12f, 0f, 0f, 0.3f, Wave.Noise, 3f))),
            Splash = Clip("sfx_salpicadura", () => Render(0.35f,
                new Note(0f, 0.32f, 0f, 0f, 0.45f, Wave.Noise, 2.5f),
                new Note(0f, 0.2f, 180f, 60f, 0.3f, Wave.Sine, 2f))),
            Victory = Clip("sfx_victoria", () => Render(1.5f,
                new Note(0f, 0.2f, 523.25f, 523.25f, 0.3f, Wave.Triangle, 1.2f),
                new Note(0.16f, 0.2f, 659.25f, 659.25f, 0.3f, Wave.Triangle, 1.2f),
                new Note(0.32f, 0.2f, 784f, 784f, 0.3f, Wave.Triangle, 1.2f),
                new Note(0.48f, 0.95f, 1046.5f, 1046.5f, 0.32f, Wave.Triangle, 0.8f),
                new Note(0.48f, 0.95f, 1318.5f, 1318.5f, 0.15f, Wave.Sine, 0.8f),
                new Note(0.48f, 0.95f, 261.6f, 261.6f, 0.2f, Wave.Triangle, 0.8f))),
            GameOver = Clip("sfx_gameover", () => Render(1.7f,
                new Note(0f, 0.32f, 392f, 392f, 0.3f, Wave.Triangle, 1f),
                new Note(0.3f, 0.32f, 329.6f, 329.6f, 0.3f, Wave.Triangle, 1f),
                new Note(0.6f, 0.35f, 261.6f, 261.6f, 0.3f, Wave.Triangle, 1f),
                new Note(0.95f, 0.7f, 246.9f, 207.7f, 0.3f, Wave.Triangle, 0.8f))),
            Snip = Clip("sfx_corte", () => Render(0.3f,
                new Note(0f, 0.05f, 0f, 0f, 0.5f, Wave.Noise, 3f),
                new Note(0f, 0.06f, 3200f, 2400f, 0.25f, Wave.Sine, 2f),
                new Note(0.12f, 0.05f, 0f, 0f, 0.5f, Wave.Noise, 3f),
                new Note(0.12f, 0.06f, 3400f, 2600f, 0.25f, Wave.Sine, 2f)))
        };
    }

    private static AudioClip Clip(string name, Func<float[]> generate)
    {
        string path = $"{AudioFolder}/{name}.wav";
        if (!regenerateAssets)
        {
            var existing = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (existing != null) return existing;
        }

        WriteWav(path, generate());
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    }

    private static float[] Render(float totalDuration, params Note[] notes)
    {
        var data = new float[Mathf.CeilToInt(totalDuration * SampleRate)];
        var rng = new System.Random(1234);

        foreach (Note note in notes)
        {
            int start = (int)(note.Start * SampleRate);
            int count = (int)(note.Duration * SampleRate);
            double phase = 0.0;
            float filtered = 0f;

            for (int i = 0; i < count && start + i < data.Length; i++)
            {
                float t = i / (float)count;
                float frequency = Mathf.Lerp(note.FreqFrom, note.FreqTo, t);
                phase += 2.0 * Math.PI * frequency / SampleRate;

                float sample;
                switch (note.Wave)
                {
                    case Wave.Square:
                        sample = Math.Sin(phase) >= 0.0 ? 0.6f : -0.6f;
                        break;
                    case Wave.Triangle:
                        sample = (float)(2.0 / Math.PI * Math.Asin(Math.Sin(phase)));
                        break;
                    case Wave.Noise:
                        filtered += 0.35f * ((float)(rng.NextDouble() * 2.0 - 1.0) - filtered); // Ruido suavizado.
                        sample = filtered * 1.8f;
                        break;
                    default:
                        sample = (float)Math.Sin(phase);
                        break;
                }

                float attack = Mathf.Clamp01(i / (0.005f * SampleRate));
                float release = Mathf.Pow(1f - t, note.Decay);
                data[start + i] += sample * note.Volume * attack * release;
            }
        }

        float peak = 0f;
        foreach (float value in data) peak = Mathf.Max(peak, Mathf.Abs(value));
        if (peak > 0.85f)
        {
            for (int i = 0; i < data.Length; i++) data[i] *= 0.85f / peak;
        }
        return data;
    }

    private static void WriteWav(string assetPath, float[] samples)
    {
        using (var stream = new FileStream(assetPath, FileMode.Create))
        using (var writer = new BinaryWriter(stream))
        {
            int dataBytes = samples.Length * 2;
            writer.Write(new[] { 'R', 'I', 'F', 'F' });
            writer.Write(36 + dataBytes);
            writer.Write(new[] { 'W', 'A', 'V', 'E' });
            writer.Write(new[] { 'f', 'm', 't', ' ' });
            writer.Write(16);                 // Tamaño del bloque fmt.
            writer.Write((short)1);           // PCM.
            writer.Write((short)1);           // Mono.
            writer.Write(SampleRate);
            writer.Write(SampleRate * 2);     // Bytes por segundo.
            writer.Write((short)2);           // Bytes por muestra.
            writer.Write((short)16);          // Bits por muestra.
            writer.Write(new[] { 'd', 'a', 't', 'a' });
            writer.Write(dataBytes);
            foreach (float sample in samples)
                writer.Write((short)(Mathf.Clamp(sample, -1f, 1f) * short.MaxValue));
        }
    }

    // ==================================================================
    // Efectos de partículas
    // ==================================================================

    private static Effects CreateEffects()
    {
        return new Effects
        {
            Sparkle = EffectPrefab("FX_Brillo", Gold, Pink, 30, new Vector2(0.5f, 0.9f), new Vector2(1.5f, 3.5f), new Vector2(0.06f, 0.16f), -0.15f),
            Mud = EffectPrefab("FX_Lodo", MudColor, new Color(0.24f, 0.15f, 0.07f), 22, new Vector2(0.4f, 0.7f), new Vector2(2f, 4f), new Vector2(0.08f, 0.2f), 1.5f),
            Paint = EffectPrefab("FX_Pintura", PaintColor, HotPink, 26, new Vector2(0.4f, 0.8f), new Vector2(2f, 4.5f), new Vector2(0.08f, 0.2f), 1.2f),
            Water = EffectPrefab("FX_Agua", new Color(0.6f, 0.85f, 1f), Color.white, 26, new Vector2(0.4f, 0.8f), new Vector2(2f, 4f), new Vector2(0.06f, 0.16f), 1.3f)
        };
    }

    private static GameObject EffectPrefab(string name, Color colorA, Color colorB, int burst, Vector2 lifetime, Vector2 speed, Vector2 size, float gravity)
    {
        return GetOrCreatePrefab($"{PrefabsFolder}/Efectos/{name}.prefab", () =>
        {
            var go = new GameObject(name);
            AddParticles(go, false, 0f, burst, lifetime, speed, size, gravity, new ParticleSystem.MinMaxGradient(colorA, colorB),
                ParticleSystemShapeType.Sphere, 0.3f, true);
            return go;
        });
    }

    private static ParticleSystem AddParticles(GameObject go, bool loop, float rate, int burst, Vector2 lifetime, Vector2 speed, Vector2 size,
        float gravity, ParticleSystem.MinMaxGradient color, ParticleSystemShapeType shapeType, float shapeValue, bool shrink)
    {
        var particles = go.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.duration = loop ? 2f : 1f;
        main.loop = loop;
        main.playOnAwake = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = color;
        main.gravityModifier = gravity;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 600;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = true;
        emission.rateOverTime = rate;
        if (burst > 0) emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burst) });

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = shapeType;
        if (shapeType == ParticleSystemShapeType.Cone)
        {
            shape.angle = shapeValue;
            shape.radius = 0.2f;
        }
        else
        {
            shape.radius = shapeValue;
        }

        if (shrink)
        {
            ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = particles.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));
        }
        else
        {
            ParticleSystem.RotationOverLifetimeModule rotation = particles.rotationOverLifetime;
            rotation.enabled = true;
            rotation.z = new ParticleSystem.MinMaxCurve(-4f, 4f);
        }

        var particleRenderer = go.GetComponent<ParticleSystemRenderer>();
        particleRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        particleRenderer.sharedMaterial = ParticleMaterial();
        return particles;
    }

    private static Material ParticleMaterial()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(ParticleMaterialPath);
        if (material != null) return material;

        string path = $"{MaterialsFolder}/Mat_Particula.mat";
        material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        material = new Material(shader);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    // ==================================================================
    // Utilidades: materiales, prefabs, primitivas, textos, UI, serialización
    // ==================================================================

    private static Material Mat(string name, Color color, float smoothness, float metallic = 0f, Color? emission = null)
    {
        if (MaterialCache.TryGetValue(name, out Material cached)) return cached;

        string path = $"{MaterialsFolder}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool exists = material != null;

        if (!exists || regenerateAssets)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (!exists) material = new Material(shader);
            else material.shader = shader;

            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Glossiness", smoothness);
            material.SetFloat("_Metallic", metallic);

            if (emission.HasValue)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", emission.Value);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                material.DisableKeyword("_EMISSION");
            }

            if (!exists) AssetDatabase.CreateAsset(material, path);
            else EditorUtility.SetDirty(material);
        }

        MaterialCache[name] = material;
        return material;
    }

    private static GameObject GetOrCreatePrefab(string path, Func<GameObject> build)
    {
        if (!regenerateAssets)
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing;
        }

        GameObject temp = build();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(temp, path);
        Object.DestroyImmediate(temp);
        return prefab;
    }

    private static GameObject Spawn(GameObject prefab, Transform parent, Vector3 position, float yaw = 0f, float scale = 1f)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        instance.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        instance.transform.localScale = Vector3.one * scale;
        return instance;
    }

    private static Transform Group(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    /// <summary>Crea una primitiva hija (sin collider, salvo que keepCollider sea true).</summary>
    private static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPosition, Vector3 localScale,
        Material material, Vector3? localEuler = null, bool keepCollider = false)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = Quaternion.Euler(localEuler ?? Vector3.zero);
        go.transform.localScale = localScale;

        if (!keepCollider)
        {
            Collider collider = go.GetComponent<Collider>();
            if (collider != null) Object.DestroyImmediate(collider);
        }

        if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
        return go;
    }

    private static TextMeshPro Label3D(string name, string text, Transform parent, Vector3 worldPosition, Vector2 size, Color color, float maxFontSize)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(worldPosition, Quaternion.identity);

        var label = go.AddComponent<TextMeshPro>();
        if (TMP_Settings.defaultFontAsset != null) label.font = TMP_Settings.defaultFontAsset;
        label.text = text;
        label.color = color;
        label.alignment = TextAlignmentOptions.Center;
        label.fontStyle = FontStyles.Bold;
        label.enableAutoSizing = true;
        label.fontSizeMin = 0.3f;
        label.fontSizeMax = maxFontSize;
        label.rectTransform.sizeDelta = size;
        return label;
    }

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = 5; // UI
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
    {
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void Stretch(RectTransform rect, float inset = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
    }

    private static Image AddImage(RectTransform rect, Color color, bool rounded = true)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        if (rounded && uiSprite != null)
        {
            image.sprite = uiSprite;
            image.type = Image.Type.Sliced;
        }
        return image;
    }

    private static TextMeshProUGUI AddText(RectTransform rect, string text, float size, Color color, TextAlignmentOptions alignment, FontStyles style = FontStyles.Bold)
    {
        var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        if (TMP_Settings.defaultFontAsset != null) label.font = TMP_Settings.defaultFontAsset;
        label.text = text;
        label.fontSize = size;
        label.color = color;
        label.alignment = alignment;
        label.fontStyle = style;
        label.raycastTarget = false;
        return label;
    }

    private static void AddButton(Transform parent, string name, string text, Color color, Vector2 position, Vector2 size, UnityAction onClick)
    {
        var bottomCenter = new Vector2(0.5f, 0f);
        RectTransform rect = NewRect(name, parent);
        Place(rect, bottomCenter, bottomCenter, position, size);
        Image image = AddImage(rect, color);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        UnityEventTools.AddPersistentListener(button.onClick, onClick);

        RectTransform labelRect = NewRect("Texto", rect);
        Stretch(labelRect);
        AddText(labelRect, text, 38f, Color.white, TextAlignmentOptions.Center);
    }

    /// <summary>Asigna campos [SerializeField] privados como si se arrastraran en el Inspector.</summary>
    private static void Wire(Object target, params (string name, object value)[] values)
    {
        var serialized = new SerializedObject(target);
        foreach (var (name, value) in values)
        {
            SerializedProperty property = serialized.FindProperty(name);
            if (property == null)
            {
                Debug.LogWarning($"[Nivel2Builder] El campo '{name}' no existe en {target.GetType().Name}.");
                continue;
            }

            switch (value)
            {
                case null:
                    property.objectReferenceValue = null;
                    break;
                case Object reference:
                    property.objectReferenceValue = reference;
                    break;
                case Enum enumValue:
                    property.enumValueIndex = Convert.ToInt32(enumValue);
                    break;
                case int intValue:
                    property.intValue = intValue;
                    break;
                case float floatValue:
                    property.floatValue = floatValue;
                    break;
                case bool boolValue:
                    property.boolValue = boolValue;
                    break;
                case string stringValue:
                    property.stringValue = stringValue;
                    break;
                case Vector3 vectorValue:
                    property.vector3Value = vectorValue;
                    break;
                case Color colorValue:
                    property.colorValue = colorValue;
                    break;
                default:
                    Debug.LogWarning($"[Nivel2Builder] Tipo no soportado para '{name}': {value.GetType().Name}");
                    break;
            }
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetObjectArray(Object target, string name, params Object[] values)
    {
        var serialized = new SerializedObject(target);
        SerializedProperty property = serialized.FindProperty(name);
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++)
            property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static bool SceneHasComponent<T>(Scene scene) where T : Component
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.GetComponentInChildren<T>(true) != null) return true;
        }
        return false;
    }

    private static Transform FindChildRecursive(Transform root, string name)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == name) return child;
        }
        return null;
    }

    private static Bounds RendererBounds(GameObject go)
    {
        Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    /// <summary>Límites de las mallas visibles del jugador (ignora objetos desactivados como "Geometry").</summary>
    private static Bounds VisualBounds(GameObject player)
    {
        bool found = false;
        var bounds = new Bounds(player.transform.position, Vector3.zero);
        foreach (Renderer renderer in player.GetComponentsInChildren<Renderer>(false))
        {
            if (!renderer.enabled || renderer.name.StartsWith(AccessoryPrefix, StringComparison.Ordinal)) continue;
            if (!found)
            {
                bounds = renderer.bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }
        return bounds;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
        string leaf = Path.GetFileName(path);
        if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }

    /// <summary>Añade las escenas menu y nivel2 a la lista de escenas del build si faltan.</summary>
    private static void EnsureBuildScenes()
    {
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        bool changed = false;

        if (File.Exists(MenuScenePath) && !scenes.Exists(s => s.path == MenuScenePath))
        {
            scenes.Insert(0, new EditorBuildSettingsScene(MenuScenePath, true));
            changed = true;
        }

        if (!scenes.Exists(s => s.path == LevelScenePath))
        {
            scenes.Add(new EditorBuildSettingsScene(LevelScenePath, true));
            changed = true;
        }

        if (changed) EditorBuildSettings.scenes = scenes.ToArray();
    }
}

/// <summary>
/// Ejecuta acciones pendientes del Nivel 2 en cuanto Unity está en modo edición
/// (no en Play ni compilando). Cada acción se pide creando su archivo en Library/
/// (ej. Library/Nivel2_CambiarObstaculos.pendiente); se borra al ejecutarse, así que solo ocurre una vez.
/// </summary>
[InitializeOnLoad]
internal static class Nivel2PendingActions
{
    private static readonly (string file, Action action)[] Requests =
    {
        ("Library/Nivel2_CambiarAMiku.pendiente", Nivel2Builder.SwapToMikuMenu),
        ("Library/Nivel2_CambiarObstaculos.pendiente", Nivel2Builder.RebuildObstaclesMenu),
        ("Library/Nivel2_OcultarAccesorios.pendiente", Nivel2Builder.HideAccessoriesMenu)
    };

    static Nivel2PendingActions()
    {
        if (Application.isBatchMode) return;
        EditorApplication.delayCall += TryRun;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += TryRun;
        };
    }

    private static void TryRun()
    {
        bool anyPending = false;
        foreach (var (file, _) in Requests)
        {
            if (File.Exists(file)) anyPending = true;
        }
        if (!anyPending) return;

        // En Play se espera a salir (lo avisa playModeStateChanged); si está compilando, se reintenta.
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += TryRun;
            return;
        }

        foreach (var (file, action) in Requests)
        {
            if (!File.Exists(file)) continue;
            File.Delete(file);
            action();
        }
    }
}

/// <summary>
/// La primera vez que Unity compila este script, ofrece construir el nivel automáticamente.
/// </summary>
[InitializeOnLoad]
internal static class Nivel2BuilderFirstRun
{
    static Nivel2BuilderFirstRun()
    {
        if (Application.isBatchMode) return;
        EditorApplication.delayCall += AskOnce;
    }

    private static void AskOnce()
    {
        // Espera a que Unity termine de compilar/importar antes de preguntar.
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += AskOnce;
            return;
        }

        string key = "Nivel2Builder.Preguntado:" + Application.dataPath;
        if (EditorPrefs.GetBool(key, false) || EditorApplication.isPlayingOrWillChangePlaymode) return;
        EditorPrefs.SetBool(key, true);

        // Si el nivel ya se construyó alguna vez, no preguntamos.
        if (AssetDatabase.IsValidFolder("Assets/Prefabs/Nivel2")) return;

        if (EditorUtility.DisplayDialog("Nivel 2 – Pasarela de Moda",
                "Se instaló el constructor del Nivel 2.\n\n¿Quieres construir el nivel ahora en la escena nivel2?\n\n(También puedes hacerlo cuando quieras desde el menú superior: Nivel 2 > Construir nivel)",
                "Construir ahora", "Después"))
        {
            Nivel2Builder.Build(false);
        }
    }
}
