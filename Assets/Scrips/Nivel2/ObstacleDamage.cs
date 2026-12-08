using UnityEngine;

/// <summary>
/// Peligro que arruina el outfit: esmalte derramado, cangrejos, tijeras, perchas, aspersores, agujas...
/// Funciona con collider TRIGGER (recomendado) o SÓLIDO (lo detecta PlayerHealth con
/// OnControllerColliderHit). Resta glamour, empuja al jugador y da retroalimentación.
/// Opcionalmente se mueve (ida y vuelta, gira o se balancea como péndulo) y puede ser
/// intermitente (solo hace daño mientras está "encendido", como un aspersor).
/// </summary>
public class ObstacleDamage : MonoBehaviour
{
    public enum MovementMode
    {
        Ninguno,
        IdaYVuelta,
        Rotar,
        Pendulo
    }

    [Header("Daño")]
    [Tooltip("Nombre que aparece en pantalla al recibir el golpe (Lodo, Pintura, Rama...).")]
    [SerializeField] private string hazardName = "Lodo";
    [SerializeField, Min(0f)] private float damage = 15f;
    [Tooltip("Fuerza del empuje hacia atrás. 0 = sin empuje.")]
    [SerializeField, Min(0f)] private float knockbackForce = 8f;
    [Tooltip("Daño continuo mientras el jugador esté dentro (ideal para charcos de lodo).")]
    [SerializeField] private bool damageOverTime = false;
    [Tooltip("Cada cuántos segundos se aplica el daño continuo.")]
    [SerializeField, Min(0.05f)] private float tickInterval = 0.5f;
    [Tooltip("Se destruye después de golpear (ej. un globo de pintura).")]
    [SerializeField] private bool destroyOnHit = false;

    [Header("Retroalimentación (opcional)")]
    [SerializeField] private AudioClip hitClip;
    [SerializeField, Range(0f, 1f)] private float hitVolume = 1f;
    [Tooltip("Prefab de partículas (salpicadura) que aparece en el jugador al ser golpeado.")]
    [SerializeField] private GameObject hitEffectPrefab;
    [SerializeField, Min(0f)] private float effectLifetime = 2f;

    [Header("Movimiento (barreras móviles / ramas)")]
    [SerializeField] private MovementMode movement = MovementMode.Ninguno;
    [Tooltip("Dirección del movimiento de ida y vuelta (espacio global).")]
    [SerializeField] private Vector3 moveDirection = Vector3.right;
    [Tooltip("Distancia máxima desde la posición inicial hacia cada lado.")]
    [SerializeField, Min(0f)] private float moveDistance = 3f;
    [Tooltip("Velocidad de la oscilación.")]
    [SerializeField, Min(0f)] private float moveSpeed = 1.5f;
    [Tooltip("Desfase para que varias barreras no se muevan sincronizadas.")]
    [SerializeField] private float timeOffset = 0f;
    [Tooltip("Grados por segundo en cada eje (modo Rotar).")]
    [SerializeField] private Vector3 rotationSpeed = new Vector3(0f, 90f, 0f);
    [Tooltip("Eje local del balanceo (modo Pendulo). (0,0,1) = se mece de lado a lado.")]
    [SerializeField] private Vector3 swingAxis = Vector3.forward;
    [Tooltip("Ángulo máximo del balanceo en grados (modo Pendulo). Usa Move Speed como velocidad.")]
    [SerializeField, Range(0f, 90f)] private float swingAngle = 50f;

    [Header("Intermitente (aspersores, trampas)")]
    [Tooltip("Si está activo, el peligro se enciende y apaga en ciclos y solo daña mientras está encendido.")]
    [SerializeField] private bool intermittent = false;
    [SerializeField, Min(0.1f)] private float activeDuration = 1.5f;
    [SerializeField, Min(0f)] private float inactiveDuration = 2f;
    [Tooltip("Objeto que solo se ve mientras el peligro está encendido (ej. el chorro de agua).")]
    [SerializeField] private GameObject activeVisual;

    /// <summary>False mientras un obstáculo intermitente está apagado.</summary>
    public bool IsHazardActive => hazardActive;

    private Vector3 startPosition;
    private Quaternion startLocalRotation;
    private float nextTickTime;
    private bool hazardActive = true;
    private Collider ownCollider;

    // Al añadir el script en el editor: si no hay collider, crea un BoxCollider trigger.
    private void Reset()
    {
        if (!TryGetComponent(out Collider col))
        {
            col = gameObject.AddComponent<BoxCollider>();
            col.isTrigger = true;
        }
    }

    private void Awake()
    {
        ownCollider = GetComponent<Collider>();
        if (ownCollider == null)
            Debug.LogWarning($"[ObstacleDamage] '{name}' no tiene Collider: no podrá dañar al jugador.");
    }

    private void Start()
    {
        startPosition = transform.position;
        startLocalRotation = transform.localRotation;

        if (intermittent)
        {
            hazardActive = ComputeHazardActive();
            if (activeVisual != null) activeVisual.SetActive(hazardActive);
        }
    }

    private void Update()
    {
        UpdateHazardState();

        switch (movement)
        {
            case MovementMode.IdaYVuelta:
                float offset = Mathf.Sin((Time.time + timeOffset) * moveSpeed) * moveDistance;
                transform.position = startPosition + moveDirection.normalized * offset;
                break;

            case MovementMode.Rotar:
                transform.Rotate(rotationSpeed * Time.deltaTime, Space.Self);
                break;

            case MovementMode.Pendulo:
                float angle = Mathf.Sin((Time.time + timeOffset) * moveSpeed) * swingAngle;
                transform.localRotation = startLocalRotation * Quaternion.AngleAxis(angle, swingAxis);
                break;
        }
    }

    // --- Ciclo encendido/apagado (modo intermitente) ---

    private bool ComputeHazardActive()
    {
        float cycle = activeDuration + inactiveDuration;
        return cycle <= 0f || Mathf.Repeat(Time.time + timeOffset, cycle) < activeDuration;
    }

    private void UpdateHazardState()
    {
        if (!intermittent) return;

        bool active = ComputeHazardActive();
        if (active == hazardActive) return;

        hazardActive = active;
        if (activeVisual != null) activeVisual.SetActive(active);
    }

    // --- Detección con collider TRIGGER ---

    private void OnTriggerEnter(Collider other)
    {
        if (TryGetPlayer(other, out PlayerHealth player)) HandleContact(player);
    }

    private void OnTriggerStay(Collider other)
    {
        // Los intermitentes también revisan "Stay": si ya estabas dentro cuando se encienden, te dañan.
        if ((damageOverTime || intermittent) && TryGetPlayer(other, out PlayerHealth player)) HandleContact(player);
    }

    // --- Lógica de daño (también la llama PlayerHealth con colliders sólidos) ---

    /// <summary>Aplica el daño de este obstáculo al jugador respetando los tiempos de espera.</summary>
    public void HandleContact(PlayerHealth player)
    {
        if (player == null || !isActiveAndEnabled || !hazardActive) return;

        if (damageOverTime)
        {
            if (Time.time < nextTickTime) return;
            nextTickTime = Time.time + tickInterval;
            ApplyDamage(player, true);
        }
        else
        {
            // La invulnerabilidad de PlayerHealth evita que el golpe se repita cada frame.
            ApplyDamage(player, false);
        }
    }

    private void ApplyDamage(PlayerHealth player, bool continuous)
    {
        bool applied = player.TakeDamage(damage, GetPushOrigin(player.transform.position), knockbackForce, continuous);
        if (!applied) return;

        if (hitClip != null)
            AudioSource.PlayClipAtPoint(hitClip, player.transform.position, hitVolume);

        if (hitEffectPrefab != null)
        {
            GameObject effect = Instantiate(hitEffectPrefab, player.transform.position + Vector3.up, Quaternion.identity);
            if (effectLifetime > 0f) Destroy(effect, effectLifetime);
        }

        if (GameManager.Instance != null)
            GameManager.Instance.ShowMessage($"¡{hazardName}! -{Mathf.CeilToInt(damage)} Glamour");

        if (destroyOnHit) Destroy(gameObject);
    }

    /// <summary>Punto desde donde se empuja: el borde del obstáculo más cercano al jugador.</summary>
    private Vector3 GetPushOrigin(Vector3 playerPosition)
    {
        if (ownCollider == null) return transform.position;

        Vector3 closest = ownCollider.bounds.ClosestPoint(playerPosition);
        // Si el jugador está dentro del volumen, empujamos desde el centro.
        return (closest - playerPosition).sqrMagnitude < 0.0001f ? transform.position : closest;
    }

    private static bool TryGetPlayer(Collider other, out PlayerHealth player)
    {
        player = null;
        return other.CompareTag("Player") && other.TryGetComponent(out player);
    }

    // Dibuja en la vista Scene el recorrido de las barreras móviles.
    private void OnDrawGizmosSelected()
    {
        if (movement != MovementMode.IdaYVuelta) return;

        Vector3 center = Application.isPlaying ? startPosition : transform.position;
        Vector3 delta = moveDirection.normalized * moveDistance;
        Gizmos.color = Color.magenta;
        Gizmos.DrawLine(center - delta, center + delta);
        Gizmos.DrawWireSphere(center - delta, 0.2f);
        Gizmos.DrawWireSphere(center + delta, 0.2f);
    }
}
