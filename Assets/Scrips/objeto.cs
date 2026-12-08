using UnityEngine;
using UnityEngine.SceneManagement;
public class objeto : MonoBehaviour
{
   void OnTriggerEnter(Collider other)
   {
      if (other.CompareTag("Player"))
      {
         SceneManager.LoadScene("nivel2");
      }
   }
}
