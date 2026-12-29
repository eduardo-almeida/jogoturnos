using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public class MenuNavigation : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Initialize()
    {
        if (SceneManager.GetActiveScene().name != "Tela_Inicial")
            return;

        if (FindFirstObjectByType<MenuNavigation>() == null)
            new GameObject("Menu Navigation").AddComponent<MenuNavigation>();
    }

    private void Start()
    {
        foreach (Button button in FindObjectsByType<Button>(FindObjectsSortMode.None))
        {
            if (button.gameObject.name == "Novo")
            {
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(OpenCharacterSelection);
                continue;
            }

            Text label = button.GetComponentInChildren<Text>();
            if (label != null && label.text.Trim().ToLowerInvariant() == "novo")
            {
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(OpenCharacterSelection);
                continue;
            }

            TMP_Text tmpLabel = button.GetComponentInChildren<TMP_Text>();
            if (tmpLabel == null || tmpLabel.text.Trim().ToLowerInvariant() != "novo")
                continue;

            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(OpenCharacterSelection);
        }
    }

    public void OpenCharacterSelection()
    {
        SceneManager.LoadScene("Selecao_Personagem");
    }
}
