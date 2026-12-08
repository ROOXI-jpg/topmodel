using UnityEngine;

/// <summary>
/// Meta del nivel: la Pasarela Principal / Alfombra Roja.
/// Al cruzar el trigger comprueba que el jugador llegó con vida (y, si se configura,
/// con un mínimo de estilo), enciende la celebración y pide la Victoria al GameManager.
/// </summary>
public class RunwayGoal : MonoBehaviour
{
    [Header("Requisitos")]
    [Tooltip("Puntos de estilo mínimos para poder desfilar (0 = sin requisito).")]
    [SerializeField, Min(0)] private int requiredStylePoints = 0;

    [Header("Celebración (opcional)")]
    [Tooltip("Objetos que se encienden al ganar: confeti, focos, público... Se ocultan al iniciar.")]
    [SerializeField] private GameObject[] activateOnVictory;

    private bool reached;

    // Al añadir el script en el editor: si no hay collider, crea un BoxCollider trigger.
    private void Reset()
    {
        EnsureTriggerCollider();
    }

    private void Awake()
    {
        EnsureTriggerCollider();
        SetCelebration(false);
    }

    private void OnTriggerEnter(Collider other)
    {
        if (reached || !other.CompareTag("Player")) return;

        // Solo cuenta si el jugador llega con vida.
        if (!other.TryGetComponent(out PlayerHealth playerHealth) || playerHealth.IsDead) return;

        GameManager gameManager = GameManager.Instance;
        if (gameManager == null)
        {
            Debug.LogError("[RunwayGoal] No hay GameManager en la escena.");
            return;
        }

        if (gameManager.IsLevelOver) return;

        if (gameManager.StylePoints < requiredStylePoints)
        {
            gameManager.ShowMessage($"¡Te falta estilo para desfilar! {gameManager.StylePoints}/{requiredStylePoints}");
            return;
        }

        reached = true;
        SetCelebration(true);
        gameManager.Victory();
    }

    private void SetCelebration(bool active)
    {
        if (activateOnVictory == null) return;

        foreach (GameObject item in activateOnVictory)
        {
            if (item == null) continue;

            item.SetActive(active);

            if (active)
            {
                // Las partículas siguen animándose aunque el juego quede en pausa (timeScale = 0).
                foreach (ParticleSystem particles in item.GetComponentsInChildren<ParticleSystem>(true))
                {
                    ParticleSystem.MainModule main = particles.main;
                    main.useUnscaledTime = true;
                }
            }
        }
    }

    private void EnsureTriggerCollider()
    {
        if (!TryGetComponent(out Collider col))
            col = gameObject.AddComponent<BoxCollider>();

        if (col is MeshCollider meshCollider && !meshCollider.convex)
            meshCollider.convex = true;

        col.isTrigger = true;
    }
}
