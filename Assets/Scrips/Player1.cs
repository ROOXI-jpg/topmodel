using UnityEngine;

public class Player1 : MonoBehaviour
{

    string Nombre ="Player1";
    int Vida = 100;
    public float Velocidad = 5.0f;
    public float FuerzaSalto= 5.0f;

    bool enSuelo = true;

    Rigidbody rb;
    Renderer render;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        rb = GetComponent<Rigidbody>();
        render = GetComponent<Renderer>();
    }

    // Update is called once per frame
    void Update()
    {
        //Debug.Log("hola mundo");

        float horizontal = Input.GetAxis("Horizontal");
        float vertical = Input.GetAxis("Vertical");
        //Debug.Log("Horizontal: " + horizontal + " Vertical: " + vertical);
        rb.linearVelocity = new Vector3(horizontal * Velocidad, rb.linearVelocity.y, vertical * Velocidad);

        if (Input.GetKeyDown(KeyCode.Space) && enSuelo)
        {
            Debug.Log(enSuelo);
            enSuelo = false;
            
            rb.AddForce(Vector3.up * FuerzaSalto, ForceMode.Impulse);
            Color[] colores = { Color.red, Color.blue, Color.green, Color.yellow, Color.black };
            render.material.color = colores[Random.Range(0, colores.Length)];
        }


    }
    
    void OnCollisionEnter(Collision collision)
    {
        if (collision.gameObject.CompareTag("suelo"))
        {
            enSuelo = true;
        }
    }




}
