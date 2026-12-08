using System.Collections;
using StarterAssets;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Controla el flujo del Nivel 2 (Pasarela de Moda):
/// puntos de estilo, HUD de glamour, mensajes, Game Over y Victoria.
/// Debe haber UNO por escena (no usa DontDestroyOnLoad, así se reinicia limpio con la escena).
/// </summary>
[DefaultExecutionOrder(-100)] // Se inicializa antes que los demás scripts del nivel.
public class GameManager : MonoBehaviour
{
    /// <summary>Acceso global desde otros scripts: GameManager.Instance.AddStylePoints(...)</summary>
    public static GameManager Instance { get; private set; }

    // Títulos de rango (1 a 5 estrellas) según el % de estilo conseguido.
    private static readonly string[] RankTitles =
    {
        "Principiante", "Con Estilo", "Fashionista", "Supermodelo", "Ícono de la Moda"
    };

    [Header("Jugador")]
    [Tooltip("PlayerHealth del PlayerArmature. Si se deja vacío, se busca por el tag 'Player'.")]
    [SerializeField] private PlayerHealth player;

    [Header("HUD - Glamour (vida)")]
    [SerializeField] private Slider glamourSlider;
    [Tooltip("Image 'Fill' del Slider (opcional). Cambia de color según el glamour restante.")]
    [SerializeField] private Image glamourFill;
    [SerializeField] private TMP_Text glamourText;
    [SerializeField] private Color fullGlamourColor = new Color(1f, 0.41f, 0.71f);  // Rosa
    [SerializeField] private Color lowGlamourColor = new Color(0.45f, 0.29f, 0.16f); // Café "lodo"

    [Header("HUD - Estilo")]
    [SerializeField] private TMP_Text styleText;
    [SerializeField] private TMP_Text itemsText;

    [Header("HUD - Mensajes y efectos (opcional)")]
    [Tooltip("Texto central para avisos: '+50 Estilo (Corona)', '¡Lodo! -15 Glamour'...")]
    [SerializeField] private TMP_Text messageText;
    [SerializeField, Min(0.1f)] private float messageDuration = 1.5f;
    [Tooltip("Image a pantalla completa (alpha 0) que parpadea al recibir daño.")]
    [SerializeField] private Image damageFlash;
    [SerializeField, Range(0f, 1f)] private float damageFlashAlpha = 0.35f;
    [SerializeField, Min(0.05f)] private float damageFlashDuration = 0.3f;

    [Header("Paneles")]
    [SerializeField] private GameObject hudPanel;
    [SerializeField] private GameObject gameOverPanel;
    [SerializeField] private TMP_Text gameOverStatsText;
    [SerializeField] private GameObject victoryPanel;
    [SerializeField] private TMP_Text victoryStatsText;
    [SerializeField] private TMP_Text victoryRankText;

    [Header("Fin del nivel")]
    [Tooltip("Segundos (tiempo real) antes de mostrar el panel final.")]
    [SerializeField, Min(0f)] private float endPanelDelay = 1f;
    [Tooltip("Pausa el juego (Time.timeScale = 0) al mostrar el panel final.")]
    [SerializeField] private bool pauseOnEnd = true;
    [Tooltip("Al perder, reinicia el nivel solo (sin esperar a que pulse un botón).")]
    [SerializeField] private bool autoRestartOnGameOver = false;
    [SerializeField, Min(0f)] private float autoRestartDelay = 3f;
    [Tooltip("Puntos extra por cada punto de glamour que quede al llegar a la pasarela.")]
    [SerializeField, Min(0)] private int bonusPerGlamourPoint = 2;

    [Header("Escenas (deben estar en File > Build Profiles > Scene List)")]
    [SerializeField] private string menuSceneName = "menu";
    [Tooltip("Escena del siguiente nivel. Vacío = volver al menú.")]
    [SerializeField] private string nextSceneName = "";

    [Header("Audio (opcional)")]
    [SerializeField] private AudioSource sfxSource;
    [SerializeField] private AudioClip victoryClip;
    [SerializeField] private AudioClip gameOverClip;

    public int StylePoints { get; private set; }
    public int MaxStylePoints { get; private set; }
    public int ItemsCollected { get; private set; }
    public int TotalItems { get; private set; }
    public bool IsLevelOver { get; private set; }

    private float levelTime;
    private Coroutine messageRoutine;
    private Coroutine flashRoutine;

    // ------------------------------------------------------------------
    // Ciclo de vida
    // ------------------------------------------------------------------

    private void Awake()
    {
        // El GameManager de la escena actual siempre es el válido.
        Instance = this;

        // Time.timeScale persiste entre escenas: si venimos de un panel en pausa, lo restauramos.
        Time.timeScale = 1f;

        SetActiveSafe(hudPanel, true);
        SetActiveSafe(gameOverPanel, false);
        SetActiveSafe(victoryPanel, false);

        if (messageText != null) messageText.text = string.Empty;

        if (damageFlash != null)
        {
            damageFlash.raycastTarget = false; // Que nunca bloquee los clics de los botones.
            SetAlpha(damageFlash, 0f);
        }
    }

    private void Start()
    {
        if (player == null)
        {
            GameObject playerObject = GameObject.FindGameObjectWithTag("Player");
            if (playerObject != null) player = playerObject.GetComponent<PlayerHealth>();
        }

        if (player == null)
            Debug.LogWarning("[GameManager] No se encontró un PlayerHealth en el objeto con tag 'Player'.");

        SetPlayerControl(true);
        RefreshStyleUI();
    }

    private void Update()
    {
        if (!IsLevelOver) levelTime += Time.deltaTime;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ------------------------------------------------------------------
    // Coleccionables / Puntos de estilo
    // ------------------------------------------------------------------

    /// <summary>Cada FashionCollectible se registra al iniciar para conocer el total del nivel.</summary>
    public void RegisterCollectible(int points)
    {
        TotalItems++;
        MaxStylePoints += Mathf.Max(points, 0);
        RefreshStyleUI();
    }

    /// <summary>Suma puntos de estilo al recoger una prenda o accesorio.</summary>
    public void AddStylePoints(int points, string itemName)
    {
        if (IsLevelOver) return;

        StylePoints += points;
        ItemsCollected++;
        RefreshStyleUI();
        ShowMessage($"+{points} Estilo ({itemName})");
    }

    private void RefreshStyleUI()
    {
        if (styleText != null) styleText.text = $"Estilo: {StylePoints}";
        if (itemsText != null) itemsText.text = $"Prendas: {ItemsCollected}/{TotalItems}";
    }

    // ------------------------------------------------------------------
    // Glamour (vida) y retroalimentación
    // ------------------------------------------------------------------

    /// <summary>PlayerHealth llama a este método cada vez que cambia el glamour.</summary>
    public void UpdateGlamourUI(float current, float max)
    {
        float percent = max > 0f ? current / max : 0f;

        if (glamourSlider != null)
        {
            glamourSlider.minValue = 0f;
            glamourSlider.maxValue = max;
            glamourSlider.value = current;
        }

        if (glamourFill != null)
            glamourFill.color = Color.Lerp(lowGlamourColor, fullGlamourColor, percent);

        if (glamourText != null)
            glamourText.text = $"Glamour: {Mathf.CeilToInt(current)}/{Mathf.CeilToInt(max)}";
    }

    /// <summary>Muestra un aviso temporal en el centro de la pantalla.</summary>
    public void ShowMessage(string message)
    {
        if (messageText == null) return;

        if (messageRoutine != null) StopCoroutine(messageRoutine);
        messageRoutine = StartCoroutine(MessageRoutine(message));
    }

    /// <summary>Destello de color en pantalla al recibir daño.</summary>
    public void FlashDamage()
    {
        if (damageFlash == null) return;

        if (flashRoutine != null) StopCoroutine(flashRoutine);
        flashRoutine = StartCoroutine(FlashRoutine());
    }

    private IEnumerator MessageRoutine(string message)
    {
        messageText.text = message;
        yield return new WaitForSecondsRealtime(messageDuration);
        messageText.text = string.Empty;
        messageRoutine = null;
    }

    private IEnumerator FlashRoutine()
    {
        float elapsed = 0f;
        while (elapsed < damageFlashDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            SetAlpha(damageFlash, Mathf.Lerp(damageFlashAlpha, 0f, elapsed / damageFlashDuration));
            yield return null;
        }

        SetAlpha(damageFlash, 0f);
        flashRoutine = null;
    }

    // ------------------------------------------------------------------
    // Fin del nivel
    // ------------------------------------------------------------------

    /// <summary>Se llama cuando el glamour llega a 0.</summary>
    public void GameOver()
    {
        if (IsLevelOver) return;
        IsLevelOver = true;

        SetPlayerControl(false);
        PlayClip(gameOverClip);

        if (gameOverStatsText != null)
        {
            gameOverStatsText.text =
                "¡Tu outfit quedó arruinado!\n" +
                $"Puntos de estilo: {StylePoints}\n" +
                $"Prendas: {ItemsCollected}/{TotalItems}";
        }

        StartCoroutine(EndLevelRoutine(gameOverPanel, autoRestartOnGameOver));
    }

    /// <summary>Se llama desde RunwayGoal cuando el jugador llega vivo a la pasarela.</summary>
    public void Victory()
    {
        if (IsLevelOver) return;
        if (player != null && player.IsDead) return;
        IsLevelOver = true;

        SetPlayerControl(false);
        PlayClip(victoryClip);

        int glamourLeft = player != null ? Mathf.CeilToInt(player.CurrentGlamour) : 0;
        int glamourBonus = glamourLeft * bonusPerGlamourPoint;
        int finalScore = StylePoints + glamourBonus;
        int stars = CalculateStars();

        if (victoryStatsText != null)
        {
            victoryStatsText.text =
                $"Puntos de estilo: {StylePoints}\n" +
                $"Prendas: {ItemsCollected}/{TotalItems}\n" +
                $"Glamour restante: {glamourLeft} (+{glamourBonus})\n" +
                $"Tiempo: {FormatTime(levelTime)}\n\n" +
                $"<b>PUNTAJE FINAL: {finalScore}</b>";
        }

        if (victoryRankText != null)
            victoryRankText.text = $"{RankTitles[stars - 1]}\n{stars}/5 estrellas";

        StartCoroutine(EndLevelRoutine(victoryPanel, false));
    }

    private IEnumerator EndLevelRoutine(GameObject panel, bool restartAfter)
    {
        if (endPanelDelay > 0f)
            yield return new WaitForSecondsRealtime(endPanelDelay);

        if (pauseOnEnd) Time.timeScale = 0f;

        SetActiveSafe(hudPanel, false);
        SetActiveSafe(panel, true);

        if (restartAfter)
        {
            yield return new WaitForSecondsRealtime(autoRestartDelay);
            RestartLevel();
        }
    }

    /// <summary>1 a 5 estrellas según el porcentaje de estilo recolectado.</summary>
    private int CalculateStars()
    {
        float ratio = MaxStylePoints > 0 ? (float)StylePoints / MaxStylePoints : 1f;

        if (ratio >= 0.9f) return 5;
        if (ratio >= 0.7f) return 4;
        if (ratio >= 0.5f) return 3;
        if (ratio >= 0.25f) return 2;
        return 1;
    }

    // ------------------------------------------------------------------
    // Botones de la UI (asignar en el OnClick() de cada Button)
    // ------------------------------------------------------------------

    public void RestartLevel()
    {
        LoadSceneSafe(SceneManager.GetActiveScene().name);
    }

    public void LoadMenu()
    {
        LoadSceneSafe(menuSceneName);
    }

    public void LoadNextLevel()
    {
        LoadSceneSafe(string.IsNullOrEmpty(nextSceneName) ? menuSceneName : nextSceneName);
    }

    public void QuitGame()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    private void LoadSceneSafe(string sceneName)
    {
        Time.timeScale = 1f;

        // Reinicio del outfit: el personaje pierde las prendas recogidas
        // (al recargar la escena, los coleccionables vuelven a aparecer en el camino).
        if (player != null) player.ResetOutfit();

        if (Application.CanStreamedLevelBeLoaded(sceneName))
            SceneManager.LoadScene(sceneName);
        else
            Debug.LogError($"[GameManager] La escena '{sceneName}' no está en File > Build Profiles > Scene List.");
    }

    // ------------------------------------------------------------------
    // Utilidades
    // ------------------------------------------------------------------

    /// <summary>Activa o desactiva el ThirdPersonController y el cursor del ratón.</summary>
    private void SetPlayerControl(bool canControl)
    {
        if (player != null)
        {
            if (player.TryGetComponent(out ThirdPersonController controller))
                controller.enabled = canControl;

            if (player.TryGetComponent(out StarterAssetsInputs inputs))
            {
                // Evita que StarterAssetsInputs vuelva a bloquear el cursor al recuperar el foco.
                inputs.cursorLocked = canControl;
                inputs.cursorInputForLook = canControl;

                if (!canControl)
                {
                    inputs.move = Vector2.zero;
                    inputs.look = Vector2.zero;
                    inputs.jump = false;
                    inputs.sprint = false;
                }
            }

            if (!canControl && player.TryGetComponent(out Animator animator))
                StopRunAnimation(animator);
        }

        // Cursor libre para poder hacer clic en los botones de los paneles.
        Cursor.lockState = canControl ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !canControl;
    }

    /// <summary>Pone el parámetro "Speed" del Animator de Starter Assets en 0 (pose idle).</summary>
    private static void StopRunAnimation(Animator animator)
    {
        if (!animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) return;

        foreach (AnimatorControllerParameter parameter in animator.parameters)
        {
            if (parameter.type == AnimatorControllerParameterType.Float && parameter.name == "Speed")
                animator.SetFloat(parameter.nameHash, 0f);
        }
    }

    private void PlayClip(AudioClip clip)
    {
        if (sfxSource != null && clip != null) sfxSource.PlayOneShot(clip);
    }

    private static string FormatTime(float seconds)
    {
        int minutes = (int)(seconds / 60f);
        int secs = (int)(seconds % 60f);
        return $"{minutes:00}:{secs:00}";
    }

    private static void SetActiveSafe(GameObject target, bool active)
    {
        if (target != null) target.SetActive(active);
    }

    private static void SetAlpha(Graphic graphic, float alpha)
    {
        Color color = graphic.color;
        color.a = alpha;
        graphic.color = color;
    }
}
