using UnityEngine;

/// <summary>Tipos de prendas/accesorios. "Ninguno" = solo da puntos, no enciende nada en el personaje.</summary>
public enum AccessoryType
{
    Ninguno,
    Bolso,
    Lentes,
    Corona,
    Tacones,
    Collar,
    Sombrero,
    Aretes,
    Vestido
}

/// <summary>
/// Coleccionable de moda (bolso, lentes, corona, tacones...).
/// Flota y gira; al tocarlo el jugador (OnTriggerEnter) suma Puntos de Estilo,
/// opcionalmente recupera glamour y enciende el accesorio visual en el personaje.
/// </summary>
public class FashionCollectible : MonoBehaviour
{
    [Header("Prenda / accesorio")]
    [SerializeField] private string itemName = "Corona";
    [SerializeField] private AccessoryType accessoryType = AccessoryType.Corona;
    [SerializeField, Min(0)] private int stylePoints = 50;
    [Tooltip("Glamour que recupera al recogerlo (0 = nada).")]
    [SerializeField, Min(0f)] private float glamourRestore = 0f;

    [Header("Animación (flotar y girar)")]
    [Tooltip("Grados por segundo alrededor del eje Y.")]
    [SerializeField] private float rotationSpeed = 90f;
    [Tooltip("Altura del movimiento arriba/abajo. 0 = no flota.")]
    [SerializeField, Min(0f)] private float bobHeight = 0.25f;
    [SerializeField, Min(0f)] private float bobSpeed = 2f;

    [Header("Efectos (opcional)")]
    [SerializeField] private AudioClip pickupClip;
    [SerializeField, Range(0f, 1f)] private float pickupVolume = 1f;
    [Tooltip("Prefab de partículas (brillos) que aparece al recogerlo.")]
    [SerializeField] private GameObject pickupEffectPrefab;
    [SerializeField, Min(0f)] private float effectLifetime = 2f;

    public int StylePoints => stylePoints;
    public AccessoryType Type => accessoryType;

    private Vector3 startPosition;
    private float bobOffset;
    private bool collected;

    // Se ejecuta al añadir el script en el editor: deja el collider listo como trigger.
    private void Reset()
    {
        EnsureTriggerCollider();
    }

    private void Awake()
    {
        EnsureTriggerCollider();
    }

    private void Start()
    {
        startPosition = transform.position;
        bobOffset = Random.value * Mathf.PI * 2f; // Para que no floten todos sincronizados.

        if (GameManager.Instance != null)
            GameManager.Instance.RegisterCollectible(stylePoints);
        else
            Debug.LogWarning($"[FashionCollectible] '{name}': no hay GameManager en la escena.");
    }

    private void Update()
    {
        transform.Rotate(0f, rotationSpeed * Time.deltaTime, 0f, Space.World);

        if (bobHeight > 0f)
        {
            Vector3 position = startPosition;
            position.y += Mathf.Sin(Time.time * bobSpeed + bobOffset) * bobHeight;
            transform.position = position;
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (collected || !other.CompareTag("Player")) return;

        GameManager gameManager = GameManager.Instance;
        if (gameManager != null && gameManager.IsLevelOver) return;

        collected = true;

        if (gameManager != null)
            gameManager.AddStylePoints(stylePoints, itemName);

        if (other.TryGetComponent(out PlayerHealth playerHealth))
        {
            if (glamourRestore > 0f) playerHealth.Heal(glamourRestore);
            playerHealth.EquipAccessory(accessoryType);
        }

        if (pickupClip != null)
            AudioSource.PlayClipAtPoint(pickupClip, transform.position, pickupVolume);

        if (pickupEffectPrefab != null)
        {
            GameObject effect = Instantiate(pickupEffectPrefab, transform.position, Quaternion.identity);
            if (effectLifetime > 0f) Destroy(effect, effectLifetime);
        }

        Destroy(gameObject);
    }

    /// <summary>Garantiza un collider trigger en este mismo objeto (crea un SphereCollider si no hay).</summary>
    private void EnsureTriggerCollider()
    {
        if (!TryGetComponent(out Collider col))
            col = gameObject.AddComponent<SphereCollider>();

        // Un MeshCollider solo puede ser trigger si es convexo.
        if (col is MeshCollider meshCollider && !meshCollider.convex)
            meshCollider.convex = true;

        col.isTrigger = true;
    }
}
