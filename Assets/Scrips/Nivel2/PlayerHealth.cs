using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Relaciona un tipo de accesorio con el objeto visual que se enciende en el personaje.
/// Ej.: Corona -> objeto "Acc_Corona" hijo del hueso Head del PlayerArmature.
/// </summary>
[System.Serializable]
public class AccessorySlot
{
    [Tooltip("Tipo de accesorio que enciende este objeto.")]
    public AccessoryType type;

    [Tooltip("Objeto hijo del personaje (ej. una corona dentro del hueso Head). Se oculta al iniciar.")]
    public GameObject visual;
}

/// <summary>
/// Vida del jugador ("Glamour"). Va en el PlayerArmature (junto al ThirdPersonController).
/// Recibe daño de los obstáculos, se cura con algunos coleccionables, parpadea al ser golpeado,
/// aplica un empuje (knockback) y avisa al GameManager cuando el glamour llega a 0.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerHealth : MonoBehaviour
{
    [Header("Glamour (vida)")]
    [SerializeField, Min(1f)] private float maxGlamour = 100f;
    [Tooltip("Segundos de invulnerabilidad después de recibir un golpe.")]
    [SerializeField, Min(0f)] private float invulnerabilityTime = 1f;
    [Tooltip("Si el jugador cae por debajo de esta altura (eje Y), pierde todo el glamour.")]
    [SerializeField] private float fallDeathHeight = -20f;

    [Header("Retroalimentación")]
    [Tooltip("Velocidad del parpadeo del personaje al recibir daño.")]
    [SerializeField, Min(0.02f)] private float blinkInterval = 0.1f;
    [Tooltip("Qué tan rápido se frena el empuje (knockback). Más alto = frena antes.")]
    [SerializeField, Min(0.1f)] private float knockbackDamping = 6f;
    [Tooltip("Opcional. Si se deja vacío los sonidos se reproducen en la posición del jugador.")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip hurtClip;
    [SerializeField] private AudioClip healClip;

    [Header("Accesorios visuales (opcional)")]
    [SerializeField] private AccessorySlot[] accessorySlots;

    public float CurrentGlamour { get; private set; }
    public float MaxGlamour => maxGlamour;
    public bool IsDead { get; private set; }
    public bool IsInvulnerable => invulnerableTimer > 0f;

    private CharacterController controller;
    private Renderer[] renderers;
    private bool[] rendererDefaults;
    private Vector3 knockbackVelocity;
    private float invulnerableTimer;
    private Coroutine blinkRoutine;

    // ------------------------------------------------------------------
    // Ciclo de vida
    // ------------------------------------------------------------------

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        CurrentGlamour = maxGlamour;

        // Guardamos todos los renderers (incluidos accesorios ocultos) para el parpadeo.
        renderers = GetComponentsInChildren<Renderer>(true);
        rendererDefaults = new bool[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
            rendererDefaults[i] = renderers[i].enabled;

        // Los accesorios empiezan ocultos hasta que se recoge el ítem correspondiente.
        ResetOutfit();
    }

    private void Start()
    {
        RefreshUI();
    }

    private void Update()
    {
        if (invulnerableTimer > 0f) invulnerableTimer -= Time.deltaTime;

        ApplyKnockback();
        CheckFall();
    }

    // El CharacterController no genera OnCollisionEnter: los obstáculos SÓLIDOS
    // (no trigger) se detectan aquí y se les pide que apliquen su daño.
    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        ObstacleDamage obstacle = hit.collider.GetComponentInParent<ObstacleDamage>();
        if (obstacle != null) obstacle.HandleContact(this);
    }

    // ------------------------------------------------------------------
    // API pública
    // ------------------------------------------------------------------

    /// <summary>
    /// Resta glamour. Devuelve true si el daño se aplicó.
    /// continuous = true para daño por segundo (lodo): ignora la invulnerabilidad y no empuja.
    /// </summary>
    public bool TakeDamage(float amount, Vector3 sourcePosition, float knockbackForce = 0f, bool continuous = false)
    {
        if (IsDead || amount <= 0f) return false;
        if (!continuous && IsInvulnerable) return false;

        GameManager gameManager = GameManager.Instance;
        if (gameManager != null && gameManager.IsLevelOver) return false;

        CurrentGlamour = Mathf.Max(0f, CurrentGlamour - amount);
        RefreshUI();
        PlayClip(hurtClip);
        if (gameManager != null) gameManager.FlashDamage();

        if (knockbackForce > 0f && !continuous)
        {
            Vector3 direction = transform.position - sourcePosition;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) direction = -transform.forward;
            knockbackVelocity = direction.normalized * knockbackForce;
        }

        if (CurrentGlamour <= 0f)
        {
            Die();
            return true;
        }

        if (!continuous) invulnerableTimer = invulnerabilityTime;
        StartBlink(continuous ? 0.2f : Mathf.Max(invulnerabilityTime, 0.3f));
        return true;
    }

    /// <summary>Recupera glamour (sin pasar del máximo).</summary>
    public void Heal(float amount)
    {
        if (IsDead || amount <= 0f) return;

        CurrentGlamour = Mathf.Min(maxGlamour, CurrentGlamour + amount);
        RefreshUI();
        PlayClip(healClip);
    }

    /// <summary>Quita todos los accesorios del personaje (outfit inicial, sin prendas recogidas).</summary>
    public void ResetOutfit()
    {
        if (accessorySlots == null) return;

        foreach (AccessorySlot slot in accessorySlots)
        {
            if (slot != null && slot.visual != null) slot.visual.SetActive(false);
        }
    }

    /// <summary>Enciende el accesorio visual del tipo indicado. Devuelve true si había alguno.</summary>
    public bool EquipAccessory(AccessoryType type)
    {
        if (type == AccessoryType.Ninguno || accessorySlots == null) return false;

        bool equipped = false;
        foreach (AccessorySlot slot in accessorySlots)
        {
            if (slot != null && slot.type == type && slot.visual != null)
            {
                slot.visual.SetActive(true);
                equipped = true;
            }
        }
        return equipped;
    }

    // ------------------------------------------------------------------
    // Lógica interna
    // ------------------------------------------------------------------

    private void ApplyKnockback()
    {
        if (knockbackVelocity.sqrMagnitude < 0.01f)
        {
            knockbackVelocity = Vector3.zero;
            return;
        }

        // Movimiento extra sumado al del ThirdPersonController.
        if (controller.enabled) controller.Move(knockbackVelocity * Time.deltaTime);
        knockbackVelocity = Vector3.Lerp(knockbackVelocity, Vector3.zero, knockbackDamping * Time.deltaTime);
    }

    private void CheckFall()
    {
        if (IsDead || transform.position.y >= fallDeathHeight) return;

        GameManager gameManager = GameManager.Instance;
        if (gameManager != null && gameManager.IsLevelOver) return;

        CurrentGlamour = 0f;
        RefreshUI();
        Die();
    }

    private void Die()
    {
        if (IsDead) return;
        IsDead = true;
        StopBlink();

        GameManager gameManager = GameManager.Instance;
        if (gameManager != null)
        {
            gameManager.GameOver();
        }
        else
        {
            Debug.LogWarning("[PlayerHealth] No hay GameManager en la escena: se reinicia el nivel.");
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }

    private void RefreshUI()
    {
        if (GameManager.Instance != null)
            GameManager.Instance.UpdateGlamourUI(CurrentGlamour, maxGlamour);
    }

    private void PlayClip(AudioClip clip)
    {
        if (clip == null) return;

        if (audioSource != null) audioSource.PlayOneShot(clip);
        else AudioSource.PlayClipAtPoint(clip, transform.position);
    }

    private void StartBlink(float duration)
    {
        if (duration <= 0f || renderers.Length == 0) return;

        if (blinkRoutine != null) StopCoroutine(blinkRoutine);
        blinkRoutine = StartCoroutine(BlinkRoutine(duration));
    }

    private void StopBlink()
    {
        if (blinkRoutine != null)
        {
            StopCoroutine(blinkRoutine);
            blinkRoutine = null;
        }
        SetRenderersVisible(true);
    }

    private IEnumerator BlinkRoutine(float duration)
    {
        float elapsed = 0f;
        bool visible = true;

        while (elapsed < duration)
        {
            visible = !visible;
            SetRenderersVisible(visible);
            yield return new WaitForSeconds(blinkInterval);
            elapsed += blinkInterval;
        }

        SetRenderersVisible(true);
        blinkRoutine = null;
    }

    private void SetRenderersVisible(bool visible)
    {
        for (int i = 0; i < renderers.Length; i++)
        {
            // Al volver a mostrar respetamos los renderers que ya estaban apagados.
            if (renderers[i] != null) renderers[i].enabled = visible && rendererDefaults[i];
        }
    }
}
