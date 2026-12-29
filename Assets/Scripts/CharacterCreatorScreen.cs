using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using PsychoticLab;

public class CharacterCreatorScreen : MonoBehaviour
{
    private const string SaveKeyPrefix = "CharacterCreator.";
    private const string DestinationSceneName = "Inicio";
    private const string ExistingCharacterName = "Chr_FantasyHero_Preset_2";
    private static GameObject pendingCharacter;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterSceneLoadHandler()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Selecao_Personagem")
            return;

        if (FindFirstObjectByType<CharacterCreatorScreen>() == null)
        {
            new GameObject("Character Creator Screen").AddComponent<CharacterCreatorScreen>();
        }
    }

    private CharacterRandomizer randomizer;
    private Gender gender = Gender.Male;
    private Race race = Race.Human;
    private int hairIndex;
    private int eyebrowIndex;
    private int facialHairIndex;
    private int armorIndex;
    private int pantsIndex;
    private int skinIndex;
    private int factionIndex;
    private Font font;

    private readonly Color[] factionColors =
    {
        new Color(0.65f, 0.12f, 0.12f),
        new Color(0.16f, 0.28f, 0.58f)
    };
    private readonly string[] hairNames = { "Opção 1", "Opção 2", "Opção 3", "Opção 4", "Opção 5" };
    private readonly string[] factionNames = { "Ordem", "Caos" };
    private readonly Color[] skinColors = { new Color(1f, 0.80f, 0.68f), new Color(0.82f, 0.64f, 0.46f), new Color(0.56f, 0.41f, 0.31f), new Color(0.96f, 0.78f, 0.73f) };

    private Text hairText;
    private Text skinText;
    private Text eyebrowText;
    private Text beardText;
    private Text armorText;
    private Text pantsText;

    private void Start()
    {
        LoadSelection();
        randomizer = FindFirstObjectByType<CharacterRandomizer>();
        CreateInterface();

        if (randomizer == null)
        {
            Debug.LogWarning("CharacterRandomizer não encontrado na cena Selecao_Personagem.");
            return;
        }

        randomizer.repeatOnPlay = false;
        randomizer.CancelInvoke();
        StartCoroutine(InitializeScreen());
    }

    private void Update()
    {
        if (randomizer != null)
        {
            randomizer.repeatOnPlay = false;
            randomizer.CancelInvoke();
        }
    }

    private IEnumerator InitializeScreen()
    {
        yield return null;
        randomizer.repeatOnPlay = false;
        CancelInvoke();
        ApplySelection();
    }

    private void CreateInterface()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        EnsureEventSystem();

        Canvas canvas = CreateCanvas("CharacterCreatorCanvas");
        CreatePanel(canvas.transform, "Background", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            Vector2.zero, new Vector2(Screen.width, Screen.height), new Color(0.035f, 0.045f, 0.085f, 0.35f));

        CreateText(canvas.transform, "RPG & MMO", new Vector2(0.5f, 0.94f), new Vector2(0.5f, 0.94f),
            Vector2.zero, new Vector2(500f, 70f), 42, TextAnchor.MiddleCenter, new Color(1f, 0.72f, 0.22f));

        CreateLeftPanel(canvas.transform);
        CreateRightPanel(canvas.transform);

        Button create = CreateButton(canvas.transform, "CRIAR PERSONAGEM", new Vector2(0.5f, 0.055f),
            new Vector2(250f, 62f), new Color(0.38f, 0.31f, 0.12f, 1f));
        create.onClick.AddListener(SaveAndReturnToMenu);
    }

    private void CreateLeftPanel(Transform parent)
    {
        CreateText(parent, "FACÇÃO", new Vector2(0.14f, 0.77f), new Vector2(0.14f, 0.77f),
            Vector2.zero, new Vector2(220f, 40f), 22, TextAnchor.MiddleCenter, new Color(0.75f, 0.72f, 0.62f));

        CreateFactionButtons(parent);

        CreateText(parent, "RAÇA", new Vector2(0.14f, 0.60f), new Vector2(0.14f, 0.60f),
            Vector2.zero, new Vector2(220f, 40f), 22, TextAnchor.MiddleCenter, new Color(0.75f, 0.72f, 0.62f));

        Button human = CreateButton(parent, "Humano", new Vector2(0.09f, 0.53f), new Vector2(110f, 48f),
            race == Race.Human ? new Color(0.60f, 0.45f, 0.18f, 1f) : new Color(0.18f, 0.19f, 0.24f, 1f));
        human.onClick.AddListener(() => SetRace(Race.Human));

        Button elf = CreateButton(parent, "Elfo", new Vector2(0.19f, 0.53f), new Vector2(110f, 48f),
            race == Race.Elf ? new Color(0.60f, 0.45f, 0.18f, 1f) : new Color(0.18f, 0.19f, 0.24f, 1f));
        elf.onClick.AddListener(() => SetRace(Race.Elf));

        CreateText(parent, "GÊNERO", new Vector2(0.14f, 0.43f), new Vector2(0.14f, 0.43f),
            Vector2.zero, new Vector2(220f, 40f), 22, TextAnchor.MiddleCenter, new Color(0.75f, 0.72f, 0.62f));

        Button male = CreateButton(parent, "♂", new Vector2(0.09f, 0.36f), new Vector2(110f, 70f),
            gender == Gender.Male ? new Color(0.15f, 0.35f, 0.70f, 1f) : new Color(0.18f, 0.19f, 0.24f, 1f));
        male.onClick.AddListener(() => SetGender(Gender.Male));

        Button female = CreateButton(parent, "♀", new Vector2(0.19f, 0.36f), new Vector2(110f, 70f),
            gender == Gender.Female ? new Color(0.70f, 0.22f, 0.42f, 1f) : new Color(0.18f, 0.19f, 0.24f, 1f));
        female.onClick.AddListener(() => SetGender(Gender.Female));
    }

    private void CreateFactionButtons(Transform parent)
    {
        for (int i = 0; i < factionNames.Length; i++)
        {
            int index = i;
            float x = i == 0 ? 0.09f : 0.19f;
            Button button = CreateButton(parent, factionNames[index], new Vector2(x, 0.70f), new Vector2(110f, 58f),
                factionIndex == index ? factionColors[index] : new Color(0.18f, 0.19f, 0.24f, 1f));
            button.onClick.AddListener(() => SetFaction(index));
        }
    }

    private void SetFaction(int index)
    {
        factionIndex = index;
        if (randomizer != null && randomizer.mat != null)
        {
            randomizer.mat.SetColor("_Color_Primary", factionColors[index]);
        }
    }

    private void CreateRightPanel(Transform parent)
    {
        CreateText(parent, "APARÊNCIA", new Vector2(0.86f, 0.88f), new Vector2(0.86f, 0.88f),
            Vector2.zero, new Vector2(260f, 40f), 22, TextAnchor.MiddleCenter, new Color(0.75f, 0.72f, 0.62f));

        armorText = CreateCycleRow(parent, "Armadura", 0.78f, () => ChangeArmor(1),
            () => ChangeArmor(-1));

        pantsText = CreateCycleRow(parent, "Calça", 0.69f, () => ChangePants(1),
            () => ChangePants(-1));

        hairText = CreateCycleRow(parent, "Cabelo", 0.60f, () => hairIndex = Cycle(hairIndex, 1, 5),
            () => hairIndex = Cycle(hairIndex, -1, 5));

        eyebrowText = CreateCycleRow(parent, "Sobrancelhas", 0.51f, () => eyebrowIndex = Cycle(eyebrowIndex, 1, 10),
            () => eyebrowIndex = Cycle(eyebrowIndex, -1, 10));

        beardText = CreateCycleRow(parent, "Barba", 0.42f, () => facialHairIndex = Cycle(facialHairIndex, 1, 18),
            () => facialHairIndex = Cycle(facialHairIndex, -1, 18));

        CreateText(parent, "Cor da Pele", new Vector2(0.86f, 0.32f), new Vector2(0.86f, 0.32f),
            Vector2.zero, new Vector2(260f, 35f), 18, TextAnchor.MiddleCenter, new Color(0.75f, 0.72f, 0.62f));

        skinText = CreateText(parent, "Opção 1", new Vector2(0.86f, 0.27f), new Vector2(0.86f, 0.27f),
            Vector2.zero, new Vector2(220f, 40f), 18, TextAnchor.MiddleCenter, Color.white);

        CreateColorRow(parent, 0.19f);
    }

    private Text CreateCycleRow(Transform parent, string title, float y, System.Action next, System.Action previous)
    {
        CreateText(parent, title, new Vector2(0.86f, y + 0.04f), new Vector2(0.86f, y + 0.04f),
            Vector2.zero, new Vector2(260f, 32f), 17, TextAnchor.MiddleCenter, new Color(0.75f, 0.72f, 0.62f));

        Button left = CreateArrowButton(parent, "<", new Vector2(0.76f, y));
        left.onClick.AddListener(() => { previous(); ApplySelection(); });

        Text value = CreateText(parent, "Opção 1", new Vector2(0.86f, y), new Vector2(0.86f, y),
            Vector2.zero, new Vector2(170f, 42f), 18, TextAnchor.MiddleCenter, Color.white);

        Button right = CreateArrowButton(parent, ">", new Vector2(0.96f, y));
        right.onClick.AddListener(() => { next(); ApplySelection(); });
        return value;
    }

    private void CreateColorRow(Transform parent, float y)
    {
        float[] xs = { 0.77f, 0.82f, 0.87f, 0.92f };
        for (int i = 0; i < xs.Length; i++)
        {
            int index = i;
            Button button = CreateButton(parent, "", new Vector2(xs[index], y), new Vector2(58f, 58f), skinColors[index]);
            button.onClick.AddListener(() => { skinIndex = index; ApplySelection(); });
        }
    }

    private Button CreateArrowButton(Transform parent, string label, Vector2 position)
    {
        return CreateButton(parent, label, position, new Vector2(54f, 54f), new Color(0.30f, 0.31f, 0.38f, 1f));
    }

    private void SetGender(Gender selected)
    {
        gender = selected;
        ApplySelection();
    }

    private void SetRace(Race selected)
    {
        race = selected;
        ApplySelection();
    }

    private void ApplySelection()
    {
        if (randomizer == null)
            return;

        foreach (GameObject go in randomizer.enabledObjects)
        {
            if (go != null)
                go.SetActive(false);
        }
        randomizer.enabledObjects.Clear();

        CharacterObjectGroups cog = gender == Gender.Male ? randomizer.male : randomizer.female;
        Activate(cog.headAllElements, 0);
        Activate(cog.eyebrow, eyebrowIndex);
        armorIndex = ClampIndex(armorIndex, cog.torso);
        pantsIndex = Mathf.Clamp(pantsIndex, 0, Mathf.Max(GetPantsOptionCount(cog) - 1, 0));
        Activate(cog.torso, armorIndex);
        Activate(cog.arm_Upper_Right, 0);
        Activate(cog.arm_Upper_Left, 0);
        Activate(cog.arm_Lower_Right, 0);
        Activate(cog.arm_Lower_Left, 0);
        Activate(cog.hand_Right, 0);
        Activate(cog.hand_Left, 0);
        Activate(cog.hips, pantsIndex);
        Activate(cog.leg_Right, pantsIndex);
        Activate(cog.leg_Left, pantsIndex);

        if (gender == Gender.Male)
            Activate(cog.facialHair, facialHairIndex);

        if (randomizer.allGender.all_Hair.Count > 0)
            Activate(randomizer.allGender.all_Hair, hairIndex);
        if (randomizer.allGender.headCoverings_Base_Hair.Count > 0)
            Activate(randomizer.allGender.headCoverings_Base_Hair, hairIndex);
        if (race == Race.Elf && randomizer.allGender.elf_Ear.Count > 0)
            Activate(randomizer.allGender.elf_Ear, 0);

        if (randomizer.mat != null)
        {
            randomizer.mat.SetColor("_Color_Primary", factionColors[factionIndex]);
            randomizer.mat.SetColor("_Color_Skin", skinColors[skinIndex]);
            if (randomizer.whiteHair.Length > skinIndex)
                randomizer.mat.SetColor("_Color_Hair", randomizer.whiteHair[skinIndex % randomizer.whiteHair.Length]);
        }

        if (hairText != null)
            hairText.text = "Opção " + (hairIndex + 1);
        if (eyebrowText != null)
            eyebrowText.text = "Opção " + (eyebrowIndex + 1);
        if (beardText != null)
            beardText.text = gender == Gender.Male ? "Opção " + (facialHairIndex + 1) : "Não disponível";
        if (skinText != null)
            skinText.text = "Opção " + (skinIndex + 1);
        if (armorText != null)
            armorText.text = "Opção " + (armorIndex + 1) + "/" + cog.torso.Count;
        if (pantsText != null)
            pantsText.text = "Opção " + (pantsIndex + 1) + "/" + GetPantsOptionCount(cog);
    }

    private void ChangeArmor(int delta)
    {
        int count = randomizer == null ? 0 : GetOptionCount(GetCurrentGroups().torso);
        armorIndex = Cycle(armorIndex, delta, Mathf.Max(count, 1));
    }

    private void ChangePants(int delta)
    {
        int count = randomizer == null ? 0 : GetPantsOptionCount(GetCurrentGroups());
        pantsIndex = Cycle(pantsIndex, delta, Mathf.Max(count, 1));
    }

    private CharacterObjectGroups GetCurrentGroups()
    {
        return gender == Gender.Male ? randomizer.male : randomizer.female;
    }

    private static int GetPantsOptionCount(CharacterObjectGroups groups)
    {
        if (groups == null)
            return 0;

        return Mathf.Min(GetOptionCount(groups.hips),
            Mathf.Min(GetOptionCount(groups.leg_Right), GetOptionCount(groups.leg_Left)));
    }

    private static int GetOptionCount(System.Collections.Generic.IList<GameObject> options)
    {
        return options == null ? 0 : options.Count;
    }

    private static int ClampIndex(int index, System.Collections.Generic.IList<GameObject> options)
    {
        return options == null || options.Count == 0 ? 0 : Mathf.Clamp(index, 0, options.Count - 1);
    }

    private void LoadSelection()
    {
        gender = (Gender)Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "Gender", (int)gender), 0, 1);
        race = (Race)Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "Race", (int)race), 0, 1);
        hairIndex = Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "Hair", hairIndex), 0, 4);
        eyebrowIndex = Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "Eyebrows", eyebrowIndex), 0, 9);
        facialHairIndex = Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "FacialHair", facialHairIndex), 0, 17);
        armorIndex = Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "Armor", armorIndex), 0, 28);
        pantsIndex = Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "Pants", pantsIndex), 0, 19);
        skinIndex = Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "Skin", skinIndex), 0, skinColors.Length - 1);
        factionIndex = Mathf.Clamp(PlayerPrefs.GetInt(SaveKeyPrefix + "Faction", factionIndex), 0, factionColors.Length - 1);
    }

    private void SaveAndReturnToMenu()
    {
        if (randomizer == null)
        {
            Debug.LogError("Não foi possível iniciar: o personagem personalizado não está disponível.");
            return;
        }

        PlayerPrefs.SetInt(SaveKeyPrefix + "Gender", (int)gender);
        PlayerPrefs.SetInt(SaveKeyPrefix + "Race", (int)race);
        PlayerPrefs.SetInt(SaveKeyPrefix + "Hair", hairIndex);
        PlayerPrefs.SetInt(SaveKeyPrefix + "Eyebrows", eyebrowIndex);
        PlayerPrefs.SetInt(SaveKeyPrefix + "FacialHair", facialHairIndex);
        PlayerPrefs.SetInt(SaveKeyPrefix + "Armor", armorIndex);
        PlayerPrefs.SetInt(SaveKeyPrefix + "Pants", pantsIndex);
        PlayerPrefs.SetInt(SaveKeyPrefix + "Skin", skinIndex);
        PlayerPrefs.SetInt(SaveKeyPrefix + "Faction", factionIndex);
        PlayerPrefs.Save();

        pendingCharacter = randomizer.gameObject;
        DontDestroyOnLoad(pendingCharacter);
        SceneManager.sceneLoaded -= PlaceCharacterInDestination;
        SceneManager.sceneLoaded += PlaceCharacterInDestination;
        SceneManager.LoadScene(DestinationSceneName);
    }

    private static void PlaceCharacterInDestination(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != DestinationSceneName)
            return;

        SceneManager.sceneLoaded -= PlaceCharacterInDestination;

        if (pendingCharacter == null)
        {
            Debug.LogError("O personagem personalizado foi perdido antes de carregar a cena Inicio.");
            return;
        }

        GameObject existingCharacter = GameObject.Find(ExistingCharacterName);
        if (existingCharacter == null)
        {
            Debug.LogError("Não foi encontrado o personagem '" + ExistingCharacterName + "' na cena Inicio.");
            pendingCharacter = null;
            return;
        }

        Transform targetTransform = existingCharacter.transform;
        Vector3 position = targetTransform.position;
        Quaternion rotation = targetTransform.rotation;
        Vector3 scale = targetTransform.localScale;

        SceneManager.MoveGameObjectToScene(pendingCharacter, scene);
        pendingCharacter.transform.SetPositionAndRotation(position, rotation);
        pendingCharacter.transform.localScale = scale;
        Destroy(existingCharacter);
        pendingCharacter = null;
    }

    private void Activate(System.Collections.Generic.IList<GameObject> list, int index)
    {
        if (list == null || list.Count == 0)
            return;
        GameObject item = list[Mathf.Clamp(index, 0, list.Count - 1)];
        item.SetActive(true);
        randomizer.enabledObjects.Add(item);
    }

    private static int Cycle(int value, int delta, int count)
    {
        return (value + delta + count) % count;
    }

    private Canvas CreateCanvas(string canvasName)
    {
        GameObject canvasObject = new GameObject(canvasName, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        return canvas;
    }

    private void EnsureEventSystem()
    {
        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
        {
            new GameObject("EventSystem",
                typeof(UnityEngine.EventSystems.EventSystem),
                typeof(UnityEngine.EventSystems.StandaloneInputModule));
        }
    }

    private Image CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax,
        Vector2 anchoredPosition, Vector2 size, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;
        Image image = go.GetComponent<Image>();
        image.color = color;
        return image;
    }

    private Text CreateText(Transform parent, string content, Vector2 anchorMin, Vector2 anchorMax,
        Vector2 anchoredPosition, Vector2 size, int fontSize, TextAnchor alignment, Color color)
    {
        GameObject go = new GameObject("Text_" + content, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;

        Text text = go.GetComponent<Text>();
        text.text = content;
        text.font = font;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.resizeTextForBestFit = false;
        return text;
    }

    private Button CreateButton(Transform parent, string content, Vector2 anchorPosition, Vector2 size, Color color)
    {
        GameObject go = new GameObject("Button_" + content, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.anchorMin = anchorPosition;
        rect.anchorMax = anchorPosition;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;

        Image image = go.GetComponent<Image>();
        image.color = color;
        Button button = go.GetComponent<Button>();

        if (!string.IsNullOrEmpty(content))
        {
            Text text = CreateText(go.transform, content, Vector2.zero, Vector2.one, Vector2.zero,
                Vector2.zero, 18, TextAnchor.MiddleCenter, Color.white);
            text.raycastTarget = false;
        }
        return button;
    }
}
