using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public sealed class WorldMapController : MonoBehaviour
{
    [SerializeField, Min(60f)] private float worldWidth = 120f;
    [SerializeField, Min(50f)] private float worldDepth = 90f;
    [SerializeField, Range(40, 220)] private int terrainResolution = 140;
    [SerializeField, Range(0.5f, 1.5f)] private float playerCharacterScale = 0.85f;
    [SerializeField, Min(0.5f)] private float partyMoveSpeed = 7f;
    [SerializeField] private RuntimeAnimatorController playerMovementController;
    [SerializeField] private int seed;
    [SerializeField] private Shader vertexColorShader;

    private const float OceanHeight = -0.18f;
    private const float CoastHeight = 0.04f;
    private const int StartingShopStockPerItem = 10;
    private const int WaitDurationHours = 8;

    private readonly List<WorldLocation> locations = new List<WorldLocation>();
    private readonly List<RoadConnection> roadConnections = new List<RoadConnection>();
    private readonly List<Animator> playerAnimators = new List<Animator>();
    private readonly Dictionary<Collider, WorldLocation> locationByCollider = new Dictionary<Collider, WorldLocation>();
    private readonly Dictionary<string, ShopData> shopDataByName =
        new Dictionary<string, ShopData>(StringComparer.Ordinal);
    private readonly Dictionary<WorldLocation, Dictionary<ShopData, Dictionary<ItemData, int>>> shopStockBySettlement =
        new Dictionary<WorldLocation, Dictionary<ShopData, Dictionary<ItemData, int>>>();
    private readonly CaravanInventory caravanInventory = new CaravanInventory();
    private CaravanManager caravanManager;
    private TimeManager timeManager;
    private static readonly int IsWalkingHash = Animator.StringToHash("IsWalking");

    private Transform generatedRoot;
    private Camera mapCamera;
    private Light mapLight;
    private Mesh terrainMesh;
    private Mesh featureMesh;
    private MeshCollider terrainCollider;
    private Material terrainMaterial;
    private Material featureMaterial;
    private Material roadMaterial;
    private Material riverMaterial;
    private Material locationMaterial;
    private Material hoverOutlineMaterial;
    private Material partyMaterial;
    private MaterialPropertyBlock propertyBlock;
    private GameObject partyMarker;
    private GameObject playerCharacter;
    private GameObject pendingPlayerCharacter;
    private WorldLocation hoveredLocation;
    private LineRenderer locationHoverOutline;
    private Vector3 playerCharacterOriginalScale;
    private bool isWalking;
    private bool isPaused;
    private bool settlementScreenOpen;
    private float timeScaleBeforePause = 1f;
    private WorldLocation selectedLocation;
    private WorldLocation partyLocation;
    private WorldLocation activeSettlement;
    private SettlementBuilding[] settlementBuildings;
    private int selectedSettlementBuilding = -1;
    private Coroutine partyMovement;
    private Vector3 cameraPivot;
    private Vector3 cameraPivotBeforeSettlement;
    private float cameraYaw = 35f;
    private float cameraZoom = 62f;
    private float cameraZoomBeforeSettlement;
    private float targetCameraZoom = 62f;
    private float targetCameraZoomBeforeSettlement;
    private Vector3 settlementMarkerScaleBefore;
    private float zoomVelocity;
    private float playerCharacterGroundOffset;
    private Vector2 partyWorldPosition;
    private bool isCityJourney;
    private string journeyOrigin;
    private string journeyDestination;
    private bool inventoryViewOpen;
    private Vector2 shopScrollPosition;
    private Vector2 inventoryScrollPosition;
    private string shopMessage;
    private string statusMessage = "Mundo gerado.";
    private float statusMessageUntil;
    private GUIStyle pauseMessageStyle;
    private GUIStyle settlementTitleStyle;
    private GUIStyle settlementSubtitleStyle;
    private GUIStyle settlementSectionStyle;
    private GUIStyle settlementBuildingButtonStyle;
    private GUIStyle settlementDescriptionStyle;
    private GUIStyle settlementExitButtonStyle;

    private enum Biome
    {
        Ocean,
        Coast,
        Plains,
        ForestPine,
        ForestBroadleaf,
        ForestDark,
        Desert,
        Mountain,
        Snow,
        Swamp
    }

    private struct TerrainSample
    {
        public float height;
        public float moisture;
        public Biome biome;
        public Color color;
    }

    private sealed class WorldLocation
    {
        public string name;
        public string type;
        public Vector2 position;
        public GameObject marker;
    }

    private sealed class SettlementBuilding
    {
        public string name;
        public string description;
    }

    private sealed class RoadConnection
    {
        public WorldLocation from;
        public WorldLocation to;
        public List<Vector2> points;
    }

    private void Start()
    {
        propertyBlock = new MaterialPropertyBlock();
        caravanManager = new CaravanManager(caravanInventory);
        timeManager = GetComponent<TimeManager>();
        if (timeManager == null)
            timeManager = gameObject.AddComponent<TimeManager>();
        timeManager.Initialize(caravanManager);
        timeManager.OnNotification += HandleTimeNotification;
        LoadShopData();
        CreateMaterials();
        EnsurePresentationObjects();
        GenerateWorld();
    }

    private void HandleTimeNotification(string message)
    {
        SetStatus(message);
    }

    private void LoadShopData()
    {
        shopDataByName.Clear();
        ShopData[] loadedShops = Resources.LoadAll<ShopData>("Data/Shops");
        foreach (ShopData shop in loadedShops)
        {
            if (shop == null || string.IsNullOrWhiteSpace(shop.ShopName))
            {
                Debug.LogError("Um asset de loja está sem nome ou não pôde ser carregado.", this);
                continue;
            }

            if (shopDataByName.ContainsKey(shop.ShopName))
            {
                Debug.LogError("Há mais de um asset para a loja " + shop.ShopName + ".", this);
                continue;
            }

            shopDataByName.Add(shop.ShopName, shop);
            if (shop.Items == null)
            {
                Debug.LogError("O catálogo da loja " + shop.ShopName + " está vazio ou inválido.", shop);
                continue;
            }

            foreach (ItemData item in shop.Items)
            {
                if (item == null)
                    Debug.LogError("A loja " + shop.ShopName + " contém uma referência de item vazia.", shop);
            }
        }

        string[] requiredShops = { "Armeiro", "Ferreiro", "Coureiro", "Taverna", "Mercado" };
        foreach (string requiredShop in requiredShops)
        {
            if (!shopDataByName.ContainsKey(requiredShop))
                Debug.LogError("Não foi encontrado o asset de loja " + requiredShop + " em Resources/Data/Shops.", this);
        }
    }

    public bool PlaceCreatedCharacter(GameObject character)
    {
        if (character == null)
            return false;

        pendingPlayerCharacter = character;
        if (generatedRoot != null && locations.Count > 0)
        {
            AttachPendingPlayerCharacter();
            FrameCamera();
        }
        return true;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.spaceKey.wasPressedThisFrame)
            PauseGame();

        UpdateCameraControls();

        if (settlementScreenOpen)
        {
            SetHoveredLocation(null);
            return;
        }

        if (partyMovement != null)
        {
            SetHoveredLocation(null);
            return;
        }

        Mouse mouse = Mouse.current;
        if (mouse == null || mapCamera == null)
        {
            SetHoveredLocation(null);
            return;
        }

        Vector2 pointerPosition = mouse.position.ReadValue();
        if (IsPointerOverMapUI(pointerPosition))
        {
            SetHoveredLocation(null);
            return;
        }

        Ray ray = mapCamera.ScreenPointToRay(pointerPosition);
        bool hitSomething = Physics.Raycast(ray, out RaycastHit hit, 1000f);
        WorldLocation hovered = hitSomething && locationByCollider.TryGetValue(hit.collider, out WorldLocation location)
            ? location
            : null;
        SetHoveredLocation(hovered);

        if (!mouse.leftButton.wasPressedThisFrame || !hitSomething)
            return;

        if (hovered != null)
        {
            ResumeGame();
            SelectLocation(hovered);
            return;
        }

        if (hit.collider == terrainCollider)
        {
            Vector3 localPoint = transform.InverseTransformPoint(hit.point);
            TerrainSample sample = EvaluateTerrain(localPoint.x, localPoint.z);
            if (sample.biome == Biome.Ocean)
            {
                SetStatus("A companhia não pode caminhar pelo oceano.");
                return;
            }

            ResumeGame();
            SetStatus(BiomeName(sample.biome) + " · caminhando até o local...");
            MovePartyToPoint(new Vector2(localPoint.x, localPoint.z), null);
        }
    }

    private void OnGUI()
    {
        if (settlementScreenOpen)
        {
            DrawSettlementScreen();
            return;
        }

        GUILayout.BeginArea(new Rect(10f, 10f, 310f, 390f), GUI.skin.box);
        GUILayout.Label("MUNDO DE CAMPANHA");
        GUILayout.Label("Seed: " + seed + "   Locais: " + locations.Count);
        if (GUILayout.Button("Gerar novo mundo"))
        {
            seed = CreateRandomSeed();
            GenerateWorld();
        }

        GUILayout.Label("Dia " + timeManager.Day + " · " + timeManager.Hour.ToString("00") + ":00");
        GUILayout.Label("Comida: " + caravanManager.FoodStock.ToString("F1") +
            " · Água: " + caravanManager.WaterStock.ToString("F1"));
        GUILayout.Label("Mercenários: " + caravanManager.LivingMercenaryCount +
            " · Vida: " + caravanManager.AverageHealth.ToString("F0") +
            " · Moral: " + caravanManager.AverageMorale.ToString("F0"));
        GUILayout.Label("Moedas: " + caravanInventory.Coins);
        if (caravanManager.FoodShortageActive || caravanManager.WaterShortageActive)
            GUILayout.Label("Faltam suprimentos; vida e moral estão diminuindo.");

        if (isCityJourney)
        {
            GUILayout.Label(journeyOrigin + " → " + journeyDestination);
            GUILayout.Label("A caravana está viajando.");
        }

        bool wasEnabled = GUI.enabled;
        GUI.enabled = wasEnabled && partyMovement == null;
        if (GUILayout.Button("Acampar / Esperar 8 horas"))
            WaitEightHours();
        GUI.enabled = wasEnabled;

        if (selectedLocation != null)
        {
            GUILayout.Space(4f);
            GUILayout.Label(selectedLocation.name + " — " + selectedLocation.type);
            if (partyLocation == selectedLocation)
                GUILayout.Label("Sua companhia está aqui.");
            else if (isCityJourney)
                GUILayout.Label("A caravana está viajando.");
            else
                GUILayout.Label("Clique no mapa para caminhar até o ponto.");
        }
        GUILayout.Space(4f);
        GUILayout.Label("Espaço pausar; clique no mapa para continuar.");
        if (Time.unscaledTime < statusMessageUntil)
            GUILayout.Label(statusMessage);
        GUILayout.EndArea();

        if (mapCamera != null)
        {
            foreach (WorldLocation location in locations)
            {
                Vector3 screenPoint = mapCamera.WorldToScreenPoint(
                    transform.TransformPoint(new Vector3(location.position.x, LocationHeight(location), location.position.y)));
                if (screenPoint.z <= 0f)
                    continue;

                Rect labelRect = new Rect(screenPoint.x - 75f, Screen.height - screenPoint.y - 36f, 150f, 24f);
                GUI.Label(labelRect, location.name);
            }
        }

        if (isPaused)
        {
            if (pauseMessageStyle == null)
            {
                pauseMessageStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 30,
                    fontStyle = FontStyle.Bold
                };
            }

            GUI.Label(new Rect(Screen.width * 0.5f - 150f, Screen.height * 0.5f - 45f, 300f, 90f),
                "Pausado", pauseMessageStyle);
        }
    }

    private void DrawSettlementScreen()
    {
        if (activeSettlement == null)
            return;

        EnsureSettlementGuiStyles();
        Rect headerRect = new Rect(0f, 0f, Screen.width, 98f);
        int buildingCount = settlementBuildings != null ? settlementBuildings.Length : 0;
        SettlementBuilding selectedBuilding = selectedSettlementBuilding >= 0 &&
                                               selectedSettlementBuilding < buildingCount
            ? settlementBuildings[selectedSettlementBuilding]
            : null;
        ShopData selectedShop = !inventoryViewOpen && selectedBuilding != null
            ? FindShopData(selectedBuilding.name)
            : null;
        bool viewingCompanyRoster = !inventoryViewOpen &&
            selectedBuilding != null &&
            selectedBuilding.name == "Companhia";
        int columns = Mathf.Max(1, Mathf.Min(4, Mathf.FloorToInt((Screen.width - 64f) / 210f)));
        int rows = Mathf.Max(1, Mathf.CeilToInt(buildingCount / (float)columns));
        float footerHeight;
        if (inventoryViewOpen)
        {
            footerHeight = Mathf.Min(
                Screen.height * 0.8f,
                Mathf.Max(260f, 170f + caravanInventory.Items.Count * 42f));
        }
        else if (selectedShop != null)
        {
            int itemCount = selectedShop.Items != null ? selectedShop.Items.Count : 0;
            footerHeight = Mathf.Min(
                Screen.height * 0.8f,
                Mathf.Max(320f, 215f + itemCount * 42f));
        }
        else if (viewingCompanyRoster)
        {
            footerHeight = Mathf.Min(
                Screen.height * 0.8f,
                Mathf.Max(320f, 210f + caravanManager.Mercenaries.Count * 38f));
        }
        else
        {
            footerHeight = Mathf.Min(Screen.height * 0.7f, Mathf.Max(210f, 120f + rows * 56f));
        }

        Rect footerRect = new Rect(0f, Screen.height - footerHeight, Screen.width, footerHeight);

        Color originalColor = GUI.color;
        GUI.color = new Color(0.13f, 0.1f, 0.07f, 0.94f);
        GUI.DrawTexture(headerRect, Texture2D.whiteTexture);
        GUI.DrawTexture(footerRect, Texture2D.whiteTexture);
        GUI.color = originalColor;

        GUI.Label(new Rect(20f, 8f, Screen.width - 40f, 36f),
            activeSettlement.name.ToUpperInvariant(), settlementTitleStyle);
        GUI.Label(new Rect(20f, 43f, Screen.width - 40f, 24f),
            SettlementSubtitle(activeSettlement), settlementSubtitleStyle);
        string travelSupplies = "Dia " + timeManager.Day + " · " + timeManager.Hour.ToString("00") +
            ":00 · Comida: " + caravanManager.FoodStock.ToString("F1") +
            " · Água: " + caravanManager.WaterStock.ToString("F1") +
            " · Moedas: " + caravanInventory.Coins;
        GUI.Label(new Rect(20f, 68f, Screen.width - 40f, 22f),
            travelSupplies, settlementSubtitleStyle);
        GUI.Label(new Rect(24f, footerRect.y + 10f, Screen.width - 48f, 30f),
            inventoryViewOpen ? "INVENTÁRIO DA CARAVANA" :
            selectedShop != null ? "LOJA" :
            selectedBuilding != null && selectedBuilding.name == "Companhia"
                ? "MERCENÁRIOS DA CARAVANA"
                : "CONSTRUÇÕES",
            settlementSectionStyle);

        if (inventoryViewOpen)
        {
            DrawCaravanInventory(footerRect);
        }
        else if (selectedBuilding != null)
        {
            GUI.Label(new Rect(30f, footerRect.y + 48f, Screen.width - 60f, 34f),
                selectedBuilding.name, settlementSectionStyle);
            GUI.Label(new Rect(30f, footerRect.y + 82f, Screen.width - 60f, 55f),
                selectedShop != null && !string.IsNullOrWhiteSpace(selectedShop.Description)
                    ? selectedShop.Description
                    : selectedBuilding.description,
                settlementDescriptionStyle);
            if (selectedShop != null)
                DrawShopCatalog(selectedShop, footerRect);
            else if (selectedBuilding.name == "Companhia")
                DrawCaravanMercenaries(footerRect);
        }
        else
        {
            float margin = 24f;
            float gap = 10f;
            float buttonTop = footerRect.y + 48f;
            float buttonBottom = Screen.height - 62f;
            float buttonHeight = Mathf.Clamp(
                (buttonBottom - buttonTop - (rows - 1) * gap) / rows,
                34f,
                48f);
            float buttonWidth = (Screen.width - margin * 2f - (columns - 1) * gap) / columns;

            for (int i = 0; i < buildingCount; i++)
            {
                int row = i / columns;
                int column = i % columns;
                Rect buttonRect = new Rect(
                    margin + column * (buttonWidth + gap),
                    buttonTop + row * (buttonHeight + gap),
                    buttonWidth,
                    buttonHeight);
                if (GUI.Button(buttonRect, settlementBuildings[i].name, settlementBuildingButtonStyle))
                {
                    selectedSettlementBuilding = i;
                    inventoryViewOpen = false;
                    shopMessage = null;
                    shopScrollPosition = Vector2.zero;
                }
            }
        }

        float buttonY = Screen.height - 56f;
        if (inventoryViewOpen)
        {
            if (GUI.Button(new Rect(24f, buttonY, 190f, 38f),
                    "Voltar às construções", settlementBuildingButtonStyle))
            {
                inventoryViewOpen = false;
                inventoryScrollPosition = Vector2.zero;
            }
        }
        else
        {
            if (selectedBuilding != null &&
                GUI.Button(new Rect(24f, buttonY, 190f, 38f),
                    "Voltar às construções", settlementBuildingButtonStyle))
                selectedSettlementBuilding = -1;

            if (GUI.Button(new Rect(224f, buttonY, 190f, 38f),
                    "Inventário (" + caravanInventory.TotalQuantity + ")", settlementBuildingButtonStyle))
            {
                inventoryViewOpen = true;
                selectedSettlementBuilding = -1;
                inventoryScrollPosition = Vector2.zero;
            }
        }

        if (GUI.Button(new Rect(424f, buttonY, 190f, 38f),
                "Acampar / Esperar 8h", settlementBuildingButtonStyle))
            WaitEightHours();

        if (GUI.Button(new Rect(Screen.width - 184f, Screen.height - 56f, 160f, 38f),
                "Voltar ao mapa", settlementExitButtonStyle))
            CloseSettlementScreen();
    }

    private void DrawShopCatalog(ShopData shop, Rect footerRect)
    {
        if (shop.Items == null || shop.Items.Count == 0)
        {
            GUI.Label(new Rect(30f, footerRect.y + 112f, Screen.width - 60f, 28f),
                "Esta loja não tem itens disponíveis.", settlementDescriptionStyle);
            return;
        }

        string message = string.IsNullOrEmpty(shopMessage)
            ? "Itens comuns vão ao inventário; provisões abastecem a caravana."
            : shopMessage;
        GUI.Label(new Rect(30f, footerRect.y + 110f, Screen.width - 60f, 24f),
            message, settlementDescriptionStyle);

        float listTop = footerRect.y + 138f;
        float listHeight = Screen.height - 70f - listTop;
        if (listHeight <= 0f)
            return;

        Rect viewport = new Rect(24f, listTop, Screen.width - 48f, listHeight);
        const float rowHeight = 42f;
        float contentWidth = viewport.width - 18f;
        Rect content = new Rect(0f, 0f, contentWidth, Mathf.Max(listHeight, shop.Items.Count * rowHeight));
        shopScrollPosition = GUI.BeginScrollView(viewport, shopScrollPosition, content);

        for (int i = 0; i < shop.Items.Count; i++)
        {
            float rowY = i * rowHeight;
            Rect rowRect = new Rect(0f, rowY, contentWidth, rowHeight - 2f);
            GUI.Box(rowRect, GUIContent.none);

            ItemData item = shop.Items[i];
            if (item == null)
            {
                GUI.Label(new Rect(8f, rowY + 4f, contentWidth - 16f, 32f),
                    "Item inválido no catálogo.", settlementDescriptionStyle);
                continue;
            }

            int stock = GetShopStock(shop, item);
            string itemSummary = item.ItemName + " · " + item.BasePrice + " moedas · Estoque: " + stock;
            GUI.Label(new Rect(8f, rowY + 4f, contentWidth - 126f, 32f),
                itemSummary, settlementDescriptionStyle);

            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && stock > 0;
            bool buyClicked = GUI.Button(
                new Rect(contentWidth - 112f, rowY + 3f, 104f, 34f),
                "Comprar",
                settlementBuildingButtonStyle);
            GUI.enabled = wasEnabled;

            if (buyClicked)
                TryPurchaseFromShop(shop, item, stock);
        }

        GUI.EndScrollView();
    }

    private void DrawCaravanInventory(Rect footerRect)
    {
        string inventorySummary =
            "Moedas: " + caravanInventory.Coins +
            " · Unidades: " + caravanInventory.TotalQuantity +
            " · Peso: " + caravanInventory.TotalWeight.ToString("F1") + " kg" +
            " · Volume: " + caravanInventory.TotalVolume.ToString("F1") + " L";
        GUI.Label(new Rect(30f, footerRect.y + 48f, Screen.width - 60f, 28f),
            inventorySummary, settlementDescriptionStyle);

        float listTop = footerRect.y + 82f;
        float listHeight = Screen.height - 70f - listTop;
        if (listHeight <= 0f)
            return;

        Rect viewport = new Rect(24f, listTop, Screen.width - 48f, listHeight);
        const float rowHeight = 40f;
        float contentWidth = viewport.width - 18f;
        Rect content = new Rect(
            0f,
            0f,
            contentWidth,
            Mathf.Max(listHeight, caravanInventory.Items.Count * rowHeight));
        inventoryScrollPosition = GUI.BeginScrollView(viewport, inventoryScrollPosition, content);

        if (caravanInventory.Items.Count == 0)
        {
            GUI.Label(new Rect(8f, 4f, contentWidth - 16f, 32f),
                "O inventário está vazio.", settlementDescriptionStyle);
        }
        else
        {
            for (int i = 0; i < caravanInventory.Items.Count; i++)
            {
                InventoryEntry entry = caravanInventory.Items[i];
                float rowY = i * rowHeight;
                GUI.Box(new Rect(0f, rowY, contentWidth, rowHeight - 2f), GUIContent.none);
                GUI.Label(new Rect(8f, rowY + 4f, contentWidth - 16f, 30f),
                    entry.Item.ItemName + " x " + entry.Quantity,
                    settlementDescriptionStyle);
            }
        }

        GUI.EndScrollView();
    }

    private void DrawCaravanMercenaries(Rect footerRect)
    {
        float rowY = footerRect.y + 142f;
        for (int i = 0; i < caravanManager.Mercenaries.Count; i++)
        {
            CaravanMercenary mercenary = caravanManager.Mercenaries[i];
            Rect rowRect = new Rect(24f, rowY + i * 38f, Screen.width - 48f, 34f);
            GUI.Box(rowRect, GUIContent.none);
            GUI.Label(new Rect(rowRect.x + 10f, rowRect.y + 2f, rowRect.width - 20f, 30f),
                mercenary.Name + " · Vida: " + mercenary.Health +
                " · Moral: " + mercenary.Morale +
                " · Salário: " + mercenary.DailyWage + " moedas/dia",
                settlementDescriptionStyle);
        }
    }

    private ShopData FindShopData(string shopName)
    {
        shopDataByName.TryGetValue(shopName, out ShopData shop);
        return shop;
    }

    private int GetShopStock(ShopData shop, ItemData item)
    {
        if (activeSettlement == null || shop == null || item == null)
            return 0;

        if (!shopStockBySettlement.TryGetValue(
                activeSettlement,
                out Dictionary<ShopData, Dictionary<ItemData, int>> settlementStock))
        {
            settlementStock = new Dictionary<ShopData, Dictionary<ItemData, int>>();
            shopStockBySettlement.Add(activeSettlement, settlementStock);
        }

        if (!settlementStock.TryGetValue(shop, out Dictionary<ItemData, int> itemStock))
        {
            itemStock = new Dictionary<ItemData, int>();
            settlementStock.Add(shop, itemStock);
        }

        if (!itemStock.TryGetValue(item, out int stock))
        {
            stock = StartingShopStockPerItem;
            itemStock.Add(item, stock);
        }

        return stock;
    }

    private void SetShopStock(ShopData shop, ItemData item, int stock)
    {
        if (activeSettlement == null || shop == null || item == null)
            return;

        GetShopStock(shop, item);
        shopStockBySettlement[activeSettlement][shop][item] = Mathf.Max(0, stock);
    }

    private void TryPurchaseFromShop(ShopData shop, ItemData item, int stock)
    {
        if (stock <= 0)
        {
            shopMessage = "Este item está esgotado.";
            return;
        }

        int price = item.BasePrice;
        bool purchased = item.CaravanSupplyType == CaravanSupplyType.None
            ? caravanInventory.TryPurchase(item, price, out string error)
            : caravanManager.TryPurchaseSupply(item, price, out error);
        if (!purchased)
        {
            shopMessage = error;
            return;
        }

        SetShopStock(shop, item, stock - 1);
        shopMessage = item.CaravanSupplyType == CaravanSupplyType.None
            ? "Comprado: " + item.ItemName + " por " + price + " moedas."
            : "Suprimento adicionado à caravana: " + item.ItemName + ".";
    }

    private void EnsureSettlementGuiStyles()
    {
        if (settlementTitleStyle != null)
            return;

        settlementTitleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 24,
            fontStyle = FontStyle.Bold
        };
        settlementTitleStyle.normal.textColor = new Color(0.93f, 0.77f, 0.39f);

        settlementSubtitleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 14,
            fontStyle = FontStyle.Italic
        };
        settlementSubtitleStyle.normal.textColor = new Color(0.89f, 0.85f, 0.75f);

        settlementSectionStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 18,
            fontStyle = FontStyle.Bold
        };
        settlementSectionStyle.normal.textColor = new Color(0.95f, 0.89f, 0.72f);

        settlementBuildingButtonStyle = new GUIStyle(GUI.skin.button)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 16,
            fontStyle = FontStyle.Bold,
            wordWrap = true
        };

        settlementDescriptionStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontSize = 15,
            wordWrap = true
        };
        settlementDescriptionStyle.normal.textColor = Color.white;

        settlementExitButtonStyle = new GUIStyle(GUI.skin.button)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 15,
            fontStyle = FontStyle.Bold
        };
    }

    private string SettlementSubtitle(WorldLocation location)
    {
        switch (location.type)
        {
            case "Vila": return "Um pequeno povoado à beira da estrada.";
            case "Cidade mercantil": return "Comerciantes e viajantes se encontram aqui.";
            case "Castelo": return "Uma fortaleza domina a região.";
            case "Ruínas": return "Vestígios de uma antiga povoação.";
            case "Mosteiro": return "Um refúgio de estudo e devoção.";
            case "Acampamento": return "Um acampamento temporário na região.";
            case "Santuário": return "Um local de descanso e peregrinação.";
            case "Torre de vigia": return "Uma guarnição observa as estradas próximas.";
            default: return location.type;
        }
    }

    private SettlementBuilding[] GetSettlementBuildings(WorldLocation location)
    {
        switch (location.type)
        {
            case "Vila":
                return new[]
                {
                    new SettlementBuilding { name = "Taverna", description = "Um ponto de encontro para viajantes e rumores." },
                    new SettlementBuilding { name = "Mercado", description = "Comerciantes locais oferecem mantimentos e mercadorias." },
                    new SettlementBuilding { name = "Ferreiro", description = "Armaduras e proteções de metal." },
                    new SettlementBuilding { name = "Recrutador", description = "Conheça possíveis novos membros para a companhia." }
                };
            case "Cidade mercantil":
                return new[]
                {
                    new SettlementBuilding { name = "Mercado", description = "Comerciantes de várias regiões expõem suas mercadorias." },
                    new SettlementBuilding { name = "Taverna", description = "Encontre viajantes, rumores e contratos." },
                    new SettlementBuilding { name = "Ferreiro", description = "Armaduras e proteções de metal." },
                    new SettlementBuilding { name = "Armeiro", description = "Armas para a companhia." },
                    new SettlementBuilding { name = "Coureiro", description = "Armaduras e proteções de couro." },
                    new SettlementBuilding { name = "Companhia", description = "Mercenários e contratantes passam por este salão." },
                    new SettlementBuilding { name = "Templo", description = "Um espaço de descanso e devoção." }
                };
            case "Castelo":
                return new[]
                {
                    new SettlementBuilding { name = "Salão do senhor", description = "O governante local recebe visitantes." },
                    new SettlementBuilding { name = "Arsenal", description = "A guarnição mantém armas e armaduras." },
                    new SettlementBuilding { name = "Quartel", description = "Soldados e recrutas treinam neste pátio." },
                    new SettlementBuilding { name = "Estábulos", description = "Cavalos e carroças ficam sob os cuidados da guarnição." }
                };
            case "Ruínas":
                return new[]
                {
                    new SettlementBuilding { name = "Explorar ruínas", description = "Investigue os vestígios da antiga povoação." },
                    new SettlementBuilding { name = "Acampamento", description = "Organize a companhia antes de seguir viagem." }
                };
            case "Mosteiro":
                return new[]
                {
                    new SettlementBuilding { name = "Abadia", description = "Um refúgio de estudo e devoção." },
                    new SettlementBuilding { name = "Enfermaria", description = "Um local para tratar os feridos." },
                    new SettlementBuilding { name = "Biblioteca", description = "Os monges preservam relatos e mapas antigos." }
                };
            case "Acampamento":
                return new[]
                {
                    new SettlementBuilding { name = "Tenda do chefe", description = "O líder do acampamento recebe visitantes." },
                    new SettlementBuilding { name = "Mercador", description = "Um comerciante oferece o que conseguiu reunir." },
                    new SettlementBuilding { name = "Recrutador", description = "Procure novos membros para a companhia." }
                };
            case "Santuário":
                return new[]
                {
                    new SettlementBuilding { name = "Santuário", description = "Um espaço tranquilo para repouso e devoção." },
                    new SettlementBuilding { name = "Curandeiro", description = "Um cuidador atende os viajantes feridos." }
                };
            default:
                return new[]
                {
                    new SettlementBuilding { name = "Guarnição", description = "Os vigias protegem as estradas próximas." },
                    new SettlementBuilding { name = "Batedores", description = "Batedores observam os caminhos da região." },
                    new SettlementBuilding { name = "Acampamento", description = "Organize a companhia antes de seguir viagem." }
                };
        }
    }

    private void OpenSettlement(WorldLocation location)
    {
        if (location == null)
            return;

        BeginPause();
        SetHoveredLocation(null);
        activeSettlement = location;
        settlementBuildings = GetSettlementBuildings(location);
        selectedSettlementBuilding = -1;
        inventoryViewOpen = false;
        shopMessage = null;
        settlementScreenOpen = true;
        statusMessageUntil = 0f;
        cameraPivotBeforeSettlement = cameraPivot;
        cameraZoomBeforeSettlement = cameraZoom;
        targetCameraZoomBeforeSettlement = targetCameraZoom;

        if (location.marker != null)
        {
            settlementMarkerScaleBefore = location.marker.transform.localScale;
            location.marker.transform.localScale = settlementMarkerScaleBefore * 4f;
            cameraPivot = location.marker.transform.position +
                          Vector3.up * (3.1f * settlementMarkerScaleBefore.y);
        }
        else
        {
            cameraPivot = ToWorldPoint(location.position, 1.5f);
        }

        cameraZoom = 8f;
        targetCameraZoom = cameraZoom;
        zoomVelocity = 0f;
        ApplyCameraTransform();
    }

    private void CloseSettlementScreen()
    {
        if (activeSettlement != null && activeSettlement.marker != null)
            activeSettlement.marker.transform.localScale = settlementMarkerScaleBefore;

        settlementScreenOpen = false;
        activeSettlement = null;
        settlementBuildings = null;
        selectedSettlementBuilding = -1;
        inventoryViewOpen = false;
        shopMessage = null;
        cameraPivot = cameraPivotBeforeSettlement;
        cameraZoom = cameraZoomBeforeSettlement;
        targetCameraZoom = targetCameraZoomBeforeSettlement;
        zoomVelocity = 0f;
        ApplyCameraTransform();
    }

    private void OnDestroy()
    {
        if (timeManager != null)
            timeManager.OnNotification -= HandleTimeNotification;

        if (isPaused)
            Time.timeScale = timeScaleBeforePause;

        DestroyRuntimeObject(terrainMesh);
        DestroyRuntimeObject(featureMesh);
        DestroyRuntimeObject(terrainMaterial);
        DestroyRuntimeObject(featureMaterial);
        DestroyRuntimeObject(roadMaterial);
        DestroyRuntimeObject(riverMaterial);
        DestroyRuntimeObject(locationMaterial);
        DestroyRuntimeObject(hoverOutlineMaterial);
        DestroyRuntimeObject(partyMaterial);
    }

    private void CreateMaterials()
    {
        Shader shader = vertexColorShader;
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        if (shader == null)
        {
            Debug.LogError("Não foi possível encontrar um shader para renderizar o mapa mundial.");
            return;
        }

        terrainMaterial = new Material(shader) { name = "Campaign World Terrain" };
        featureMaterial = new Material(shader) { name = "Campaign World Features" };
        roadMaterial = new Material(shader) { name = "Campaign World Roads" };
        riverMaterial = new Material(shader) { name = "Campaign World Rivers" };
        locationMaterial = new Material(shader) { name = "Campaign World Locations" };
        hoverOutlineMaterial = new Material(shader) { name = "Campaign Location Hover Outline" };
        partyMaterial = new Material(shader) { name = "Campaign World Party" };

        SetMaterialColor(terrainMaterial, Color.white);
        SetMaterialColor(featureMaterial, Color.white);
        SetMaterialColor(roadMaterial, new Color(0.31f, 0.22f, 0.14f));
        SetMaterialColor(riverMaterial, new Color(0.16f, 0.56f, 0.82f));
        SetMaterialColor(locationMaterial, new Color(0.8f, 0.68f, 0.43f));
        SetMaterialColor(hoverOutlineMaterial, new Color(1f, 0.88f, 0.2f));
        SetMaterialColor(partyMaterial, new Color(0.67f, 0.13f, 0.1f));
    }

    private void EnsurePresentationObjects()
    {
        mapCamera = Camera.main;
        if (mapCamera == null)
        {
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            mapCamera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
        }

        mapCamera.clearFlags = CameraClearFlags.SolidColor;
        mapCamera.backgroundColor = new Color(0.1f, 0.15f, 0.21f);
        mapCamera.orthographic = true;
        mapCamera.nearClipPlane = 0.1f;
        mapCamera.farClipPlane = 1000f;

        mapLight = FindFirstObjectByType<Light>();
        if (mapLight == null)
        {
            GameObject lightObject = new GameObject("World Map Directional Light");
            mapLight = lightObject.AddComponent<Light>();
            mapLight.type = LightType.Directional;
            mapLight.intensity = 1.15f;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }
    }

    private void GenerateWorld()
    {
        if (seed == 0)
            seed = CreateRandomSeed();

        ClearGeneratedObjects();
        locations.Clear();
        roadConnections.Clear();
        locationByCollider.Clear();
        shopStockBySettlement.Clear();
        caravanInventory.Reset();
        caravanManager.Reset();
        timeManager.ResetClock();
        inventoryViewOpen = false;
        shopMessage = null;
        isCityJourney = false;
        journeyOrigin = null;
        journeyDestination = null;

        generatedRoot = new GameObject("Generated Campaign World").transform;
        generatedRoot.SetParent(transform, false);

        BuildTerrain();
        BuildNaturalFeatures();
        BuildRivers();
        BuildLocations();
        ConnectLocations();
        CreatePartyMarker();
        AttachPendingPlayerCharacter();
        FrameCamera();
        SetStatus("Mundo de campanha gerado com seed " + seed + ".");
    }

    private void BuildTerrain()
    {
        int resolutionX = terrainResolution;
        int resolutionZ = Mathf.Max(40, Mathf.RoundToInt(terrainResolution * worldDepth / worldWidth));
        int vertexCount = (resolutionX + 1) * (resolutionZ + 1);
        Vector3[] vertices = new Vector3[vertexCount];
        Color[] colors = new Color[vertexCount];
        int[] triangles = new int[resolutionX * resolutionZ * 6];

        int vertexIndex = 0;
        for (int z = 0; z <= resolutionZ; z++)
        {
            float normalizedZ = (float)z / resolutionZ;
            float worldZ = (normalizedZ - 0.5f) * worldDepth;
            for (int x = 0; x <= resolutionX; x++)
            {
                float normalizedX = (float)x / resolutionX;
                float worldX = (normalizedX - 0.5f) * worldWidth;
                TerrainSample sample = EvaluateTerrain(worldX, worldZ);
                vertices[vertexIndex] = new Vector3(worldX, sample.height, worldZ);
                colors[vertexIndex] = sample.color;
                vertexIndex++;
            }
        }

        int triangleIndex = 0;
        for (int z = 0; z < resolutionZ; z++)
        {
            for (int x = 0; x < resolutionX; x++)
            {
                int a = z * (resolutionX + 1) + x;
                int b = a + 1;
                int c = a + resolutionX + 1;
                int d = c + 1;
                triangles[triangleIndex++] = a;
                triangles[triangleIndex++] = c;
                triangles[triangleIndex++] = b;
                triangles[triangleIndex++] = b;
                triangles[triangleIndex++] = c;
                triangles[triangleIndex++] = d;
            }
        }

        terrainMesh = new Mesh { name = "Procedural Campaign Terrain" };
        terrainMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        terrainMesh.vertices = vertices;
        terrainMesh.colors = colors;
        terrainMesh.triangles = triangles;
        terrainMesh.RecalculateNormals();
        terrainMesh.RecalculateBounds();

        GameObject terrainObject = new GameObject("World Terrain");
        terrainObject.transform.SetParent(generatedRoot, false);
        terrainObject.AddComponent<MeshFilter>().sharedMesh = terrainMesh;
        terrainObject.AddComponent<MeshRenderer>().sharedMaterial = terrainMaterial;
        terrainCollider = terrainObject.AddComponent<MeshCollider>();
        terrainCollider.sharedMesh = terrainMesh;
    }

    private TerrainSample EvaluateTerrain(float x, float z)
    {
        float u = Mathf.Clamp01(x / worldWidth + 0.5f);
        float v = Mathf.Clamp01(z / worldDepth + 0.5f);
        float edgeDistance = Mathf.Max(Mathf.Abs(u - 0.5f) * 2f, Mathf.Abs(v - 0.5f) * 2f);
        float edgeFalloff = Mathf.Clamp01(1f - edgeDistance * 0.86f);

        float seedX = (seed % 10000) * 0.013f;
        float seedZ = ((seed / 10000) % 10000) * 0.019f;
        float broadNoise = Mathf.PerlinNoise((x + seedX) * 0.018f, (z + seedZ) * 0.018f);
        float detailNoise = Mathf.PerlinNoise((x - seedZ + 71f) * 0.057f, (z + seedX - 29f) * 0.057f);
        float reliefNoise = Mathf.PerlinNoise((x + seedX + 131f) * 0.034f, (z - seedZ + 53f) * 0.034f);
        float landValue = broadNoise * 0.52f + detailNoise * 0.14f + edgeFalloff * 0.34f;
        float moisture = Mathf.PerlinNoise((x + seedX + 213f) * 0.023f, (z - seedZ + 87f) * 0.023f);
        float forestPattern = Mathf.PerlinNoise((x + seedX + 347f) * 0.035f, (z - seedZ - 163f) * 0.035f);
        float temperature = 1f - Mathf.Abs(v - 0.5f) * 1.55f +
                            (Mathf.PerlinNoise((x + seedZ) * 0.012f, (z + seedX) * 0.012f) - 0.5f) * 0.25f;

        TerrainSample sample = new TerrainSample { moisture = moisture };
        if (landValue < 0.385f)
        {
            sample.biome = Biome.Ocean;
            sample.height = OceanHeight;
            sample.color = new Color(0.14f, 0.31f, 0.43f);
            return sample;
        }

        if (landValue < 0.445f)
        {
            sample.biome = Biome.Coast;
            sample.height = CoastHeight;
            sample.color = new Color(0.72f, 0.65f, 0.43f);
            return sample;
        }

        float landRelief = Mathf.Clamp01((landValue - 0.445f) / 0.555f);
        float hills = Mathf.SmoothStep(0.3f, 0.86f, reliefNoise);
        float mountainFactor = Mathf.SmoothStep(0.57f, 0.82f, broadNoise * 0.58f + reliefNoise * 0.42f);
        sample.height = 0.14f + landRelief * 0.9f + hills * 0.42f +
                        mountainFactor * (0.9f + reliefNoise * 2.8f);

        if (temperature < 0.18f && sample.height > 0.9f)
        {
            sample.biome = Biome.Snow;
            sample.color = new Color(0.78f, 0.85f, 0.8f);
        }
        else if (sample.height > 2.35f || mountainFactor > 0.74f)
        {
            sample.biome = Biome.Mountain;
            sample.color = new Color(0.46f, 0.52f, 0.39f);
        }
        else if (moisture > 0.79f && landRelief < 0.48f)
        {
            sample.biome = Biome.Swamp;
            sample.color = new Color(0.29f, 0.46f, 0.25f);
        }
        else if (temperature > 0.48f && moisture < 0.2f)
        {
            sample.biome = Biome.Desert;
            sample.color = new Color(0.73f, 0.6f, 0.38f);
        }
        else if (moisture > 0.42f)
        {
            if (forestPattern < 0.44f)
            {
                sample.biome = Biome.ForestPine;
                sample.color = new Color(0.16f, 0.43f, 0.19f);
            }
            else if (forestPattern > 0.59f)
            {
                sample.biome = Biome.ForestDark;
                sample.color = new Color(0.1f, 0.34f, 0.15f);
            }
            else
            {
                sample.biome = Biome.ForestBroadleaf;
                sample.color = new Color(0.27f, 0.57f, 0.21f);
            }
        }
        else
        {
            sample.biome = Biome.Plains;
            sample.color = new Color(0.38f, 0.65f, 0.27f);
        }

        float colorVariation = 0.9f + detailNoise * 0.18f;
        sample.color *= colorVariation;
        return sample;
    }

    private void BuildNaturalFeatures()
    {
        List<Vector3> vertices = new List<Vector3>(30000);
        List<Color> colors = new List<Color>(30000);
        List<int> triangles = new List<int>(50000);
        System.Random random = new System.Random(seed ^ 0x31C5A7);

        int forestCandidates = Mathf.RoundToInt(worldWidth * worldDepth * 0.065f);
        for (int i = 0; i < forestCandidates; i++)
        {
            float x = Range(random, -worldWidth * 0.48f, worldWidth * 0.48f);
            float z = Range(random, -worldDepth * 0.48f, worldDepth * 0.48f);
            TerrainSample sample = EvaluateTerrain(x, z);
            if (!IsForestBiome(sample.biome))
                continue;

            int treeCount = random.Next(3, 7);
            for (int tree = 0; tree < treeCount; tree++)
            {
                float treeX = x + Range(random, -2.1f, 2.1f);
                float treeZ = z + Range(random, -2.1f, 2.1f);
                TerrainSample ground = EvaluateTerrain(treeX, treeZ);
                if (!IsForestBiome(ground.biome))
                    continue;

                float scale = Range(random, 0.65f, 1.35f);
                AppendCylinder(vertices, colors, triangles,
                    new Vector3(treeX, ground.height, treeZ), 0.11f * scale, 0.48f * scale, 5,
                    new Color(0.34f, 0.23f, 0.15f));

                if (ground.biome == Biome.ForestBroadleaf)
                {
                    AppendOctahedron(vertices, colors, triangles,
                        new Vector3(treeX, ground.height + 1.02f * scale, treeZ),
                        0.72f * scale, 0.82f * scale, new Color(0.31f, 0.62f, 0.24f));
                    if (scale > 1f)
                    {
                        AppendOctahedron(vertices, colors, triangles,
                            new Vector3(treeX + 0.28f * scale, ground.height + 0.86f * scale, treeZ + 0.12f * scale),
                            0.42f * scale, 0.48f * scale, new Color(0.37f, 0.67f, 0.27f));
                    }
                }
                else if (ground.biome == Biome.ForestDark)
                {
                    AppendCone(vertices, colors, triangles,
                        new Vector3(treeX, ground.height + 0.32f * scale, treeZ), 0.7f * scale, 1.45f * scale, 7,
                        new Color(0.09f, 0.29f, 0.13f));
                    AppendCone(vertices, colors, triangles,
                        new Vector3(treeX, ground.height + 0.92f * scale, treeZ), 0.48f * scale, 1.2f * scale, 7,
                        new Color(0.12f, 0.36f, 0.16f));
                }
                else
                {
                    AppendCone(vertices, colors, triangles,
                        new Vector3(treeX, ground.height + 0.35f * scale, treeZ), 0.55f * scale, 1.25f * scale, 6,
                        new Color(0.17f, 0.43f, 0.2f));
                    AppendCone(vertices, colors, triangles,
                        new Vector3(treeX, ground.height + 0.9f * scale, treeZ), 0.36f * scale, 0.95f * scale, 6,
                        new Color(0.21f, 0.49f, 0.23f));
                }
            }
        }

        int peakCandidates = Mathf.RoundToInt(worldWidth * worldDepth * 0.009f);
        for (int i = 0; i < peakCandidates; i++)
        {
            float x = Range(random, -worldWidth * 0.47f, worldWidth * 0.47f);
            float z = Range(random, -worldDepth * 0.47f, worldDepth * 0.47f);
            TerrainSample sample = EvaluateTerrain(x, z);
            if (sample.biome != Biome.Mountain && sample.biome != Biome.Snow)
                continue;

            float radius = Range(random, 0.7f, 2f);
            float peakHeight = Range(random, 1.2f, 3.8f);
            Color color = sample.biome == Biome.Snow
                ? new Color(0.79f, 0.8f, 0.77f)
                : new Color(0.39f, 0.4f, 0.37f);
            AppendCone(vertices, colors, triangles,
                new Vector3(x, sample.height, z), radius, peakHeight, 5, color);
        }

        if (vertices.Count == 0)
            return;

        featureMesh = new Mesh { name = "Procedural Forests and Peaks" };
        featureMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        featureMesh.SetVertices(vertices);
        featureMesh.SetColors(colors);
        featureMesh.SetTriangles(triangles, 0);
        featureMesh.RecalculateNormals();
        featureMesh.RecalculateBounds();

        GameObject features = new GameObject("Forests and Mountain Peaks");
        features.transform.SetParent(generatedRoot, false);
        features.AddComponent<MeshFilter>().sharedMesh = featureMesh;
        features.AddComponent<MeshRenderer>().sharedMaterial = featureMaterial;
    }

    private void BuildRivers()
    {
        System.Random random = new System.Random(seed ^ 0x7F42A1);
        int desiredRivers = Mathf.Clamp(Mathf.RoundToInt(worldWidth / 45f), 2, 4);
        int createdRivers = 0;

        for (int attempt = 0; attempt < 160 && createdRivers < desiredRivers; attempt++)
        {
            float x = Range(random, -worldWidth * 0.4f, worldWidth * 0.4f);
            float z = Range(random, -worldDepth * 0.4f, worldDepth * 0.4f);
            TerrainSample source = EvaluateTerrain(x, z);
            if ((source.biome != Biome.Mountain && source.biome != Biome.Snow) || source.height < 1.5f)
                continue;

            List<Vector3> riverPoints = TraceRiver(x, z);
            if (riverPoints.Count < 7)
                continue;

            CreateLine("River", riverMaterial, riverPoints, 0.28f);
            createdRivers++;
        }
    }

    private List<Vector3> TraceRiver(float startX, float startZ)
    {
        List<Vector3> points = new List<Vector3>();
        HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
        Vector2 current = new Vector2(startX, startZ);
        points.Add(ToWorldPoint(current, 0.12f));

        for (int step = 0; step < 160; step++)
        {
            TerrainSample currentSample = EvaluateTerrain(current.x, current.y);
            if (step > 3 && (currentSample.biome == Biome.Ocean || currentSample.biome == Biome.Coast))
                break;

            Vector2 best = current;
            float bestHeight = currentSample.height;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                        continue;

                    Vector2 candidate = current + new Vector2(dx, dz) * 1.3f;
                    if (Mathf.Abs(candidate.x) > worldWidth * 0.49f ||
                        Mathf.Abs(candidate.y) > worldDepth * 0.49f)
                        continue;

                    Vector2Int key = new Vector2Int(Mathf.RoundToInt(candidate.x), Mathf.RoundToInt(candidate.y));
                    if (visited.Contains(key))
                        continue;

                    float candidateHeight = EvaluateTerrain(candidate.x, candidate.y).height;
                    if (candidateHeight < bestHeight - 0.015f)
                    {
                        best = candidate;
                        bestHeight = candidateHeight;
                    }
                }
            }

            if (best == current)
                break;

            current = best;
            visited.Add(new Vector2Int(Mathf.RoundToInt(current.x), Mathf.RoundToInt(current.y)));
            points.Add(ToWorldPoint(current, 0.12f));
        }

        return points;
    }

    private void BuildLocations()
    {
        System.Random random = new System.Random(seed ^ 0x4B12D3);
        string[] types =
        {
            "Vila", "Cidade mercantil", "Castelo", "Ruínas", "Mosteiro", "Acampamento", "Santuário", "Torre de vigia"
        };
        string[] firstParts =
        {
            "Corvo", "Pedra", "Pinho", "Vale", "Ferro", "Lobo", "Rio", "Cinza", "Sol", "Cervo", "Bruma", "Carvalho"
        };
        string[] secondParts =
        {
            "Forte", "douro", "campo", "marcha", "ponte", "heim", "vale", "burgo", "fim", "passo", "guarda", "lago"
        };
        List<Vector2> acceptedPositions = new List<Vector2>();
        int desiredLocations = 8;

        for (int attempt = 0; attempt < 2400 && locations.Count < desiredLocations; attempt++)
        {
            float x = Range(random, -worldWidth * 0.42f, worldWidth * 0.42f);
            float z = Range(random, -worldDepth * 0.42f, worldDepth * 0.42f);
            TerrainSample sample = EvaluateTerrain(x, z);
            if (sample.biome == Biome.Ocean || sample.biome == Biome.Coast ||
                sample.biome == Biome.Mountain || sample.biome == Biome.Snow)
                continue;

            bool tooClose = false;
            foreach (Vector2 existing in acceptedPositions)
            {
                if (Vector2.Distance(existing, new Vector2(x, z)) < 14f)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose)
                continue;

            WorldLocation location = new WorldLocation
            {
                name = firstParts[random.Next(firstParts.Length)] + secondParts[random.Next(secondParts.Length)],
                type = types[locations.Count % types.Length],
                position = new Vector2(x, z)
            };
            CreateLocationMarker(location, locations.Count);
            locations.Add(location);
            acceptedPositions.Add(location.position);
        }
    }

    private void CreateLocationMarker(WorldLocation location, int index)
    {
        GameObject marker = new GameObject(location.name);
        marker.transform.SetParent(generatedRoot, false);
        marker.transform.localPosition = new Vector3(location.position.x, LocationHeight(location), location.position.y);
        location.marker = marker;

        SphereCollider collider = marker.AddComponent<SphereCollider>();
        collider.center = new Vector3(0f, 0.85f, 0f);
        collider.radius = 1.5f;
        locationByCollider.Add(collider, location);

        Color siteColor = LocationColor(index);
        CreateLandmarkPrimitive(marker.transform, PrimitiveType.Cylinder,
            new Vector3(0f, 0.24f, 0f), new Vector3(1.05f, 0.24f, 1.05f), siteColor);

        int buildings = 2 + index % 3;
        for (int i = 0; i < buildings; i++)
        {
            float angle = (i / (float)buildings) * Mathf.PI * 2f;
            Vector3 position = new Vector3(Mathf.Cos(angle) * 0.78f, 0.75f, Mathf.Sin(angle) * 0.78f);
            CreateLandmarkPrimitive(marker.transform, PrimitiveType.Cube,
                position, new Vector3(0.55f, 0.72f, 0.52f), new Color(0.55f, 0.34f, 0.2f));
            CreateLandmarkPrimitive(marker.transform, PrimitiveType.Cube,
                position + Vector3.up * 0.52f, new Vector3(0.64f, 0.18f, 0.6f), siteColor * 0.78f);
        }

        CreateLandmarkPrimitive(marker.transform, PrimitiveType.Cylinder,
            new Vector3(0f, 1.02f, 0f), new Vector3(0.18f, 0.55f, 0.18f), siteColor);
    }

    private void CreateLandmarkPrimitive(Transform parent, PrimitiveType primitive, Vector3 localPosition, Vector3 scale, Color color)
    {
        GameObject part = GameObject.CreatePrimitive(primitive);
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = scale;
        Collider partCollider = part.GetComponent<Collider>();
        if (partCollider != null)
            partCollider.enabled = false;

        Renderer renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = locationMaterial;
        SetRendererColor(renderer, color);
    }

    private void ConnectLocations()
    {
        if (locations.Count < 2)
            return;

        HashSet<int> connected = new HashSet<int> { 0 };
        while (connected.Count < locations.Count)
        {
            int fromIndex = -1;
            int toIndex = -1;
            float shortestDistance = float.MaxValue;

            foreach (int candidateFrom in connected)
            {
                for (int candidateTo = 0; candidateTo < locations.Count; candidateTo++)
                {
                    if (connected.Contains(candidateTo))
                        continue;

                    float distance = Vector2.Distance(
                        locations[candidateFrom].position,
                        locations[candidateTo].position);
                    if (distance < shortestDistance)
                    {
                        shortestDistance = distance;
                        fromIndex = candidateFrom;
                        toIndex = candidateTo;
                    }
                }
            }

            if (fromIndex < 0 || toIndex < 0)
                break;

            List<Vector2> route = FindRoadRoute(locations[fromIndex].position, locations[toIndex].position);
            RoadConnection connection = new RoadConnection
            {
                from = locations[fromIndex],
                to = locations[toIndex],
                points = route
            };
            roadConnections.Add(connection);
            DrawRoad(connection);
            connected.Add(toIndex);
        }
    }

    private List<Vector2> FindRoadRoute(Vector2 start, Vector2 end)
    {
        if (IsDryRoadSegment(start, end))
            return new List<Vector2> { start, end };

        Vector2 direction = (end - start).normalized;
        Vector2 perpendicular = new Vector2(-direction.y, direction.x);
        Vector2 midpoint = (start + end) * 0.5f;
        for (float offset = 5f; offset <= 28f; offset += 3f)
        {
            Vector2 waypointA = midpoint + perpendicular * offset;
            if (IsDryRoadSegment(start, waypointA) && IsDryRoadSegment(waypointA, end))
                return new List<Vector2> { start, waypointA, end };

            Vector2 waypointB = midpoint - perpendicular * offset;
            if (IsDryRoadSegment(start, waypointB) && IsDryRoadSegment(waypointB, end))
                return new List<Vector2> { start, waypointB, end };
        }

        return new List<Vector2> { start, end };
    }

    private bool IsDryRoadSegment(Vector2 start, Vector2 end)
    {
        for (int i = 0; i <= 24; i++)
        {
            Vector2 point = Vector2.Lerp(start, end, i / 24f);
            if (EvaluateTerrain(point.x, point.y).biome == Biome.Ocean)
                return false;
        }
        return true;
    }

    private void DrawRoad(RoadConnection connection)
    {
        List<Vector3> points = new List<Vector3>();
        for (int segment = 1; segment < connection.points.Count; segment++)
        {
            Vector2 start = connection.points[segment - 1];
            Vector2 end = connection.points[segment];
            for (int i = segment == 1 ? 0 : 1; i <= 20; i++)
            {
                Vector2 point = Vector2.Lerp(start, end, i / 20f);
                points.Add(ToWorldPoint(point, 0.16f));
            }
        }
        CreateLine("Road", roadMaterial, points, 0.18f);
    }

    private void CreatePartyMarker()
    {
        if (locations.Count == 0)
            return;

        partyLocation = FindStartingLocation();
        if (playerCharacter != null)
        {
            PositionPlayerCharacterNearCity();
            return;
        }

        partyMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        partyMarker.name = "Player Company";
        partyMarker.transform.SetParent(generatedRoot, false);
        partyMarker.transform.localScale = new Vector3(0.82f, 0.58f, 0.82f);
        partyMarker.GetComponent<Renderer>().sharedMaterial = partyMaterial;
        Collider collider = partyMarker.GetComponent<Collider>();
        if (collider != null)
            collider.enabled = false;
        UpdatePartyPosition(partyLocation.position);
        selectedLocation = partyLocation;
    }

    private WorldLocation FindStartingLocation()
    {
        foreach (WorldLocation location in locations)
        {
            if (location.type == "Cidade mercantil")
                return location;
        }
        return locations[0];
    }

    private void AttachPendingPlayerCharacter()
    {
        if (pendingPlayerCharacter == null || locations.Count == 0)
            return;

        if (playerCharacter != null && playerCharacter != pendingPlayerCharacter)
            Destroy(playerCharacter);
        if (partyMarker != null)
            Destroy(partyMarker);

        playerCharacter = pendingPlayerCharacter;
        pendingPlayerCharacter = null;
        playerCharacterOriginalScale = playerCharacter.transform.lossyScale;

        if (playerCharacter.transform.parent != null)
            playerCharacter.transform.SetParent(null, true);
        if (playerCharacter.scene != gameObject.scene)
            SceneManager.MoveGameObjectToScene(playerCharacter, gameObject.scene);

        playerCharacter.transform.SetParent(transform, true);
        playerCharacter.transform.localScale = playerCharacterOriginalScale * playerCharacterScale;
        foreach (Collider characterCollider in playerCharacter.GetComponentsInChildren<Collider>(true))
            characterCollider.enabled = false;
        ConfigurePlayerAnimation();

        partyLocation = FindStartingLocation();
        PositionPlayerCharacterNearCity();
        selectedLocation = partyLocation;
    }

    private void PositionPlayerCharacterNearCity()
    {
        if (playerCharacter == null || partyLocation == null)
            return;

        Vector2 nearCity = partyLocation.position + new Vector2(2.4f, 1.35f);
        partyWorldPosition = nearCity;
        playerCharacterGroundOffset = 0.03f;
        playerCharacter.transform.position = PartyVisualPosition(nearCity);
    }

    private void SelectLocation(WorldLocation location)
    {
        selectedLocation = location;
        if (Vector2.Distance(partyWorldPosition, location.position) < 0.5f)
        {
            OpenSettlement(location);
            return;
        }

        MovePartyToPoint(location.position, location);
    }

    private void MovePartyToPoint(Vector2 destination, WorldLocation destinationLocation)
    {
        List<Vector2> path = FindTerrainPath(partyWorldPosition, destination);
        if (path == null)
        {
            SetStatus("Não foi possível encontrar um caminho por terra até esse ponto.");
            return;
        }

        if (path.Count == 1 && Vector2.Distance(partyWorldPosition, destination) > 0.05f &&
            IsWalkableSegment(partyWorldPosition, destination))
            path.Insert(0, partyWorldPosition);

        if (path.Count < 2)
        {
            partyLocation = destinationLocation;
            SetPartyVisualPosition(PartyVisualPosition(destination));
            isCityJourney = false;
            SetStatus(destinationLocation == null
                ? "Sua companhia já está nesse ponto."
                : "Sua companhia já está em " + destinationLocation.name + ".");
            return;
        }

        StopPartyMovement();
        if (destinationLocation != null)
            BeginCityJourney(destinationLocation);
        else
            isCityJourney = false;

        timeManager.SetCaravanMoving(true);
        partyMovement = StartCoroutine(MoveParty(path, destination, destinationLocation));
    }

    private void BeginCityJourney(WorldLocation destination)
    {
        journeyOrigin = partyLocation != null ? partyLocation.name : "Estrada";
        journeyDestination = destination.name;
        isCityJourney = true;
        SetStatus("Viagem iniciada para " + destination.name + ".");
    }

    private List<Vector2> FindTerrainPath(Vector2 start, Vector2 destination)
    {
        const float nodeSpacing = 1.5f;
        int gridWidth = Mathf.CeilToInt(worldWidth / nodeSpacing) + 1;
        int gridDepth = Mathf.CeilToInt(worldDepth / nodeSpacing) + 1;
        int nodeCount = gridWidth * gridDepth;
        int startNode = FindNearestWalkableNode(start, gridWidth, gridDepth, nodeSpacing);
        int destinationNode = FindNearestWalkableNode(destination, gridWidth, gridDepth, nodeSpacing);
        if (startNode < 0 || destinationNode < 0)
            return null;

        float[] costs = new float[nodeCount];
        int[] previous = new int[nodeCount];
        bool[] closed = new bool[nodeCount];
        bool[] isOpen = new bool[nodeCount];
        for (int i = 0; i < nodeCount; i++)
        {
            costs[i] = float.PositiveInfinity;
            previous[i] = -1;
        }

        List<int> open = new List<int> { startNode };
        costs[startNode] = 0f;
        isOpen[startNode] = true;

        while (open.Count > 0)
        {
            int bestOpenIndex = 0;
            int current = open[0];
            float bestScore = costs[current] + PathHeuristic(current, destinationNode, gridWidth, nodeSpacing);
            for (int i = 1; i < open.Count; i++)
            {
                int candidate = open[i];
                float score = costs[candidate] + PathHeuristic(candidate, destinationNode, gridWidth, nodeSpacing);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestOpenIndex = i;
                    current = candidate;
                }
            }

            open.RemoveAt(bestOpenIndex);
            isOpen[current] = false;
            if (current == destinationNode)
                return ReconstructTerrainPath(previous, current, startNode, destination, gridWidth, nodeSpacing, start);
            closed[current] = true;

            int currentX = current % gridWidth;
            int currentZ = current / gridWidth;
            Vector2 currentPosition = PathNodePosition(current, gridWidth, nodeSpacing);
            TerrainSample currentTerrain = EvaluateTerrain(currentPosition.x, currentPosition.y);
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0)
                        continue;

                    int nextX = currentX + dx;
                    int nextZ = currentZ + dz;
                    if (nextX < 0 || nextX >= gridWidth || nextZ < 0 || nextZ >= gridDepth)
                        continue;

                    int next = nextZ * gridWidth + nextX;
                    if (closed[next])
                        continue;

                    if (dx != 0 && dz != 0 &&
                        (!IsWalkableNode(currentX + dx, currentZ, gridWidth, nodeSpacing) ||
                         !IsWalkableNode(currentX, currentZ + dz, gridWidth, nodeSpacing)))
                        continue;

                    Vector2 nextPosition = PathNodePosition(next, gridWidth, nodeSpacing);
                    TerrainSample nextTerrain = EvaluateTerrain(nextPosition.x, nextPosition.y);
                    if (nextTerrain.biome == Biome.Ocean)
                        continue;

                    float distance = nodeSpacing * (dx != 0 && dz != 0 ? 1.4142f : 1f);
                    float terrainCost = nextTerrain.biome == Biome.Mountain ? 2.8f :
                        IsForestBiome(nextTerrain.biome) ? 1.35f :
                        nextTerrain.biome == Biome.Swamp ? 1.8f : 1f;
                    float slopeCost = Mathf.Abs(nextTerrain.height - currentTerrain.height) * 1.5f;
                    float nextCost = costs[current] + distance * (terrainCost + slopeCost);
                    if (nextCost >= costs[next])
                        continue;

                    costs[next] = nextCost;
                    previous[next] = current;
                    if (!isOpen[next])
                    {
                        open.Add(next);
                        isOpen[next] = true;
                    }
                }
            }
        }

        return null;
    }

    private int FindNearestWalkableNode(Vector2 position, int gridWidth, int gridDepth, float nodeSpacing)
    {
        float clampedX = Mathf.Clamp(position.x, -worldWidth * 0.5f, worldWidth * 0.5f);
        float clampedZ = Mathf.Clamp(position.y, -worldDepth * 0.5f, worldDepth * 0.5f);
        int centerX = Mathf.Clamp(Mathf.RoundToInt((clampedX + worldWidth * 0.5f) / nodeSpacing), 0, gridWidth - 1);
        int centerZ = Mathf.Clamp(Mathf.RoundToInt((clampedZ + worldDepth * 0.5f) / nodeSpacing), 0, gridDepth - 1);

        for (int radius = 0; radius <= 6; radius++)
        {
            int nearest = -1;
            float nearestDistance = float.MaxValue;
            for (int dz = -radius; dz <= radius; dz++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int x = centerX + dx;
                    int z = centerZ + dz;
                    if (!IsWalkableNode(x, z, gridWidth, nodeSpacing))
                        continue;

                    float distance = dx * dx + dz * dz;
                    if (distance < nearestDistance)
                    {
                        nearestDistance = distance;
                        nearest = z * gridWidth + x;
                    }
                }
            }

            if (nearest >= 0)
                return nearest;
        }

        return -1;
    }

    private bool IsWalkableNode(int x, int z, int gridWidth, float nodeSpacing)
    {
        int gridDepth = Mathf.CeilToInt(worldDepth / nodeSpacing) + 1;
        if (x < 0 || x >= gridWidth || z < 0 || z >= gridDepth)
            return false;
        Vector2 position = PathNodePosition(z * gridWidth + x, gridWidth, nodeSpacing);
        return EvaluateTerrain(position.x, position.y).biome != Biome.Ocean;
    }

    private Vector2 PathNodePosition(int node, int gridWidth, float nodeSpacing)
    {
        int x = node % gridWidth;
        int z = node / gridWidth;
        return new Vector2(
            Mathf.Min(-worldWidth * 0.5f + x * nodeSpacing, worldWidth * 0.5f),
            Mathf.Min(-worldDepth * 0.5f + z * nodeSpacing, worldDepth * 0.5f));
    }

    private float PathHeuristic(int from, int to, int gridWidth, float nodeSpacing)
    {
        return Vector2.Distance(
            PathNodePosition(from, gridWidth, nodeSpacing),
            PathNodePosition(to, gridWidth, nodeSpacing));
    }

    private List<Vector2> ReconstructTerrainPath(
        int[] previous,
        int destinationNode,
        int startNode,
        Vector2 destination,
        int gridWidth,
        float nodeSpacing,
        Vector2 start)
    {
        List<Vector2> path = new List<Vector2>();
        int current = destinationNode;
        path.Add(PathNodePosition(current, gridWidth, nodeSpacing));
        while (current != startNode)
        {
            current = previous[current];
            if (current < 0)
                return null;
            path.Add(PathNodePosition(current, gridWidth, nodeSpacing));
        }

        path.Reverse();
        path[0] = start;
        path[path.Count - 1] = destination;
        return SimplifyTerrainPath(path);
    }

    private List<Vector2> SimplifyTerrainPath(List<Vector2> path)
    {
        if (path.Count < 3)
            return path;

        List<Vector2> simplified = new List<Vector2> { path[0] };
        int anchor = 0;
        while (anchor < path.Count - 1)
        {
            int furthest = anchor + 1;
            for (int candidate = anchor + 2; candidate < path.Count; candidate++)
            {
                if (!IsWalkableSegment(path[anchor], path[candidate]))
                    break;
                furthest = candidate;
            }
            simplified.Add(path[furthest]);
            anchor = furthest;
        }
        return simplified;
    }

    private bool IsWalkableSegment(Vector2 from, Vector2 to)
    {
        int samples = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(from, to)));
        for (int i = 0; i <= samples; i++)
        {
            Vector2 point = Vector2.Lerp(from, to, i / (float)samples);
            if (EvaluateTerrain(point.x, point.y).biome == Biome.Ocean)
                return false;
        }
        return true;
    }

    private IEnumerator MoveParty(List<Vector2> path, Vector2 destination, WorldLocation destinationLocation)
    {
        SetWalkingAnimation(true);
        for (int i = 1; i < path.Count; i++)
        {
            Vector3 start = PartyVisualPosition(path[i - 1]);
            Vector3 end = PartyVisualPosition(path[i]);
            Vector3 forward = end - start;
            forward.y = 0f;
            if (playerCharacter != null && forward.sqrMagnitude > 0.001f)
                playerCharacter.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);

            float segmentDistance = Vector2.Distance(path[i - 1], path[i]);
            float duration = segmentDistance / partyMoveSpeed;
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01(elapsed / duration);
                partyWorldPosition = Vector2.Lerp(path[i - 1], path[i], progress);
                SetPartyVisualPosition(PartyVisualPosition(partyWorldPosition));
                yield return null;
            }
            partyWorldPosition = path[i];
            SetPartyVisualPosition(PartyVisualPosition(partyWorldPosition));
        }

        partyWorldPosition = destination;
        partyLocation = destinationLocation;
        partyMovement = null;
        timeManager.SetCaravanMoving(false);
        SetWalkingAnimation(false);
        isCityJourney = false;
        if (destinationLocation != null)
            OpenSettlement(destinationLocation);
        else
            PauseGame();
    }

    private Vector3 PartyVisualPosition(Vector2 position)
    {
        float heightOffset = playerCharacter != null ? playerCharacterGroundOffset : 0.7f;
        return ToWorldPoint(position, heightOffset);
    }

    private void UpdatePartyPosition(Vector2 position)
    {
        partyWorldPosition = position;
        if (partyMarker != null)
            partyMarker.transform.position = ToWorldPoint(position, 0.7f);
    }

    private void SetPartyVisualPosition(Vector3 position)
    {
        if (playerCharacter != null)
            playerCharacter.transform.position = position;
        else if (partyMarker != null)
            partyMarker.transform.position = position;
    }

    private void ConfigurePlayerAnimation()
    {
        isWalking = false;
        playerAnimators.Clear();
        Animator[] animators = playerCharacter.GetComponentsInChildren<Animator>(true);
        bool hasHumanoidAvatar = false;
        foreach (Animator animator in animators)
        {
            animator.applyRootMotion = false;
            animator.updateMode = AnimatorUpdateMode.Normal;
            if (!HasWalkingParameter(animator) && playerMovementController != null)
                animator.runtimeAnimatorController = playerMovementController;

            if (HasWalkingParameter(animator))
            {
                animator.SetBool(IsWalkingHash, false);
                playerAnimators.Add(animator);
            }

            if (animator.isHuman && animator.avatar != null)
            {
                hasHumanoidAvatar = true;
                WorldMapArmsIK arms = animator.GetComponent<WorldMapArmsIK>();
                if (arms == null)
                    arms = animator.gameObject.AddComponent<WorldMapArmsIK>();
                arms.Initialize(animator);
            }
        }

        if (playerAnimators.Count == 0)
            Debug.LogWarning("O personagem não tem um Animator com o parâmetro IsWalking; será movido sem animação.");
        if (!hasHumanoidAvatar)
            Debug.LogWarning("O personagem não tem um Avatar humanoide; não foi possível baixar os braços.");
    }

    private static bool HasWalkingParameter(Animator animator)
    {
        if (animator.runtimeAnimatorController == null)
            return false;
        foreach (AnimatorControllerParameter parameter in animator.parameters)
        {
            if (parameter.nameHash == IsWalkingHash && parameter.type == AnimatorControllerParameterType.Bool)
                return true;
        }
        return false;
    }

    private void SetWalkingAnimation(bool walking)
    {
        isWalking = walking;
        foreach (Animator animator in playerAnimators)
        {
            if (animator != null && animator.isActiveAndEnabled)
            {
                animator.SetBool(IsWalkingHash, walking);
                WorldMapArmsIK arms = animator.GetComponent<WorldMapArmsIK>();
                if (arms != null)
                    arms.SetWalking(walking);
            }
        }
    }

    private void StopPartyMovement()
    {
        if (partyMovement != null)
        {
            StopCoroutine(partyMovement);
            partyMovement = null;
        }
        if (timeManager != null)
            timeManager.SetCaravanMoving(false);
        SetWalkingAnimation(false);
    }

    private void WaitEightHours()
    {
        SetStatus("A caravana está esperando por 8 horas.");
        if (!timeManager.TryWaitHours(WaitDurationHours, out string error))
            SetStatus(error);
    }

    private float LocationHeight(WorldLocation location)
    {
        return EvaluateTerrain(location.position.x, location.position.y).height;
    }

    private Vector3 ToWorldPoint(Vector2 point, float heightOffset)
    {
        return transform.TransformPoint(new Vector3(
            point.x,
            EvaluateTerrain(point.x, point.y).height + heightOffset,
            point.y));
    }

    private void CreateLine(string lineName, Material material, List<Vector3> points, float width)
    {
        if (points.Count < 2)
            return;

        GameObject lineObject = new GameObject(lineName);
        lineObject.transform.SetParent(generatedRoot, true);
        LineRenderer line = lineObject.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = points.Count;
        line.SetPositions(points.ToArray());
        line.startWidth = width;
        line.endWidth = width;
        line.sharedMaterial = material;
        line.numCapVertices = 2;
        line.numCornerVertices = 2;
    }

    private void FrameCamera()
    {
        if (mapCamera == null)
            return;

        if (playerCharacter != null)
        {
            float characterScale = Mathf.Max(0.1f, playerCharacter.transform.lossyScale.y);
            cameraPivot = playerCharacter.transform.position + Vector3.up * characterScale;
        }
        else if (partyMarker != null)
        {
            cameraPivot = partyMarker.transform.position;
        }
        else
        {
            cameraPivot = transform.TransformPoint(Vector3.zero);
        }

        cameraZoom = 12f;
        targetCameraZoom = cameraZoom;
        zoomVelocity = 0f;
        ApplyCameraTransform();
    }

    private void UpdateCameraControls()
    {
        if (mapCamera == null)
            return;

        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        Vector2 movement = Vector2.zero;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed) movement.y += 1f;
            if (keyboard.sKey.isPressed) movement.y -= 1f;
            if (keyboard.dKey.isPressed) movement.x += 1f;
            if (keyboard.aKey.isPressed) movement.x -= 1f;
            if (keyboard.qKey.isPressed) cameraYaw -= 75f * Time.deltaTime;
            if (keyboard.eKey.isPressed) cameraYaw += 75f * Time.deltaTime;
        }

        Quaternion flatRotation = Quaternion.Euler(0f, cameraYaw, 0f);
        Vector3 forward = flatRotation * Vector3.forward;
        Vector3 right = flatRotation * Vector3.right;
        cameraPivot += (forward * movement.y + right * movement.x) *
                       (Mathf.Max(1f, cameraZoom * 0.22f) * Time.deltaTime);

        if (mouse != null)
        {
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                float scrollSteps = Mathf.Abs(scroll) >= 10f ? scroll / 120f : scroll;
                float zoomStep = Mathf.Max(1f, targetCameraZoom * 0.08f);
                targetCameraZoom = Mathf.Clamp(targetCameraZoom - scrollSteps * zoomStep, 8f, 120f);
            }

            if (mouse.rightButton.isPressed && mouse.delta.ReadValue().sqrMagnitude > 0f)
                cameraYaw += mouse.delta.ReadValue().x * 0.15f;
        }

        cameraZoom = Mathf.SmoothDamp(
            cameraZoom,
            targetCameraZoom,
            ref zoomVelocity,
            0.09f,
            Mathf.Infinity,
            Time.unscaledDeltaTime);
        ApplyCameraTransform();
    }

    private void ApplyCameraTransform()
    {
        Quaternion rotation = Quaternion.Euler(53f, cameraYaw, 0f);
        mapCamera.orthographic = true;
        mapCamera.orthographicSize = cameraZoom;
        mapCamera.transform.SetPositionAndRotation(
            cameraPivot - rotation * Vector3.forward * (cameraZoom * 2.2f),
            rotation);
    }

    private void SetRendererColor(Renderer targetRenderer, Color color)
    {
        if (targetRenderer == null)
            return;
        targetRenderer.GetPropertyBlock(propertyBlock);
        propertyBlock.SetColor("_BaseColor", color);
        propertyBlock.SetColor("_Color", color);
        targetRenderer.SetPropertyBlock(propertyBlock);
    }

    private void SetHoveredLocation(WorldLocation location)
    {
        if (hoveredLocation == location)
            return;

        hoveredLocation = location;
        if (location == null)
        {
            if (locationHoverOutline != null)
                locationHoverOutline.enabled = false;
            return;
        }

        if (hoverOutlineMaterial == null || generatedRoot == null)
            return;

        if (locationHoverOutline == null)
        {
            GameObject outlineObject = new GameObject("Location Hover Outline");
            outlineObject.transform.SetParent(generatedRoot, false);
            locationHoverOutline = outlineObject.AddComponent<LineRenderer>();
            locationHoverOutline.useWorldSpace = true;
            locationHoverOutline.loop = true;
            locationHoverOutline.positionCount = 48;
            locationHoverOutline.startWidth = 0.12f;
            locationHoverOutline.endWidth = 0.12f;
            locationHoverOutline.numCapVertices = 2;
            locationHoverOutline.sharedMaterial = hoverOutlineMaterial;
        }

        const float radius = 1.55f;
        for (int i = 0; i < locationHoverOutline.positionCount; i++)
        {
            float angle = i * Mathf.PI * 2f / locationHoverOutline.positionCount;
            Vector2 point = location.position + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            locationHoverOutline.SetPosition(i, ToWorldPoint(point, 0.08f));
        }
        locationHoverOutline.enabled = true;
    }

    private static void SetMaterialColor(Material material, Color color)
    {
        if (material == null)
            return;
        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color"))
            material.SetColor("_Color", color);
    }

    private void ClearGeneratedObjects()
    {
        StopPartyMovement();

        if (activeSettlement != null && activeSettlement.marker != null)
            activeSettlement.marker.transform.localScale = settlementMarkerScaleBefore;

        if (generatedRoot != null)
            DestroyRuntimeObject(generatedRoot.gameObject);
        generatedRoot = null;
        terrainCollider = null;
        partyMarker = null;
        hoveredLocation = null;
        locationHoverOutline = null;
        settlementScreenOpen = false;
        activeSettlement = null;
        settlementBuildings = null;
        selectedSettlementBuilding = -1;
        partyLocation = null;
        selectedLocation = null;

        DestroyRuntimeObject(terrainMesh);
        DestroyRuntimeObject(featureMesh);
        terrainMesh = null;
        featureMesh = null;
    }

    private void SetStatus(string message)
    {
        statusMessage = message;
        statusMessageUntil = Time.unscaledTime + 6f;
    }

    private void PauseGame()
    {
        BeginPause();
        SetStatus("Pausado");
    }

    private void BeginPause()
    {
        if (isPaused)
            return;

        timeScaleBeforePause = Time.timeScale;
        isPaused = true;
        Time.timeScale = 0f;
    }

    private void ResumeGame()
    {
        if (!isPaused)
            return;

        isPaused = false;
        Time.timeScale = timeScaleBeforePause;
        statusMessageUntil = 0f;
    }

    private static string BiomeName(Biome biome)
    {
        switch (biome)
        {
            case Biome.Ocean: return "Oceano";
            case Biome.Coast: return "Costa";
            case Biome.ForestPine: return "Floresta de coníferas";
            case Biome.ForestBroadleaf: return "Floresta temperada";
            case Biome.ForestDark: return "Floresta densa";
            case Biome.Desert: return "Deserto";
            case Biome.Mountain: return "Montanhas";
            case Biome.Snow: return "Neve";
            case Biome.Swamp: return "Pântano";
            default: return "Planícies";
        }
    }

    private static bool IsForestBiome(Biome biome)
    {
        return biome == Biome.ForestPine ||
               biome == Biome.ForestBroadleaf ||
               biome == Biome.ForestDark;
    }

    private static void AppendOctahedron(
        List<Vector3> vertices,
        List<Color> colors,
        List<int> triangles,
        Vector3 center,
        float radius,
        float height,
        Color color)
    {
        int firstVertex = vertices.Count;
        Vector3[] points =
        {
            center + Vector3.up * height,
            center - Vector3.up * height,
            center + Vector3.right * radius,
            center + Vector3.forward * radius,
            center - Vector3.right * radius,
            center - Vector3.forward * radius
        };
        vertices.AddRange(points);
        for (int i = 0; i < points.Length; i++)
            colors.Add(color * (i == 0 ? 1.12f : 1f));

        int[,] faces =
        {
            { 0, 2, 3 }, { 0, 3, 4 }, { 0, 4, 5 }, { 0, 5, 2 },
            { 1, 3, 2 }, { 1, 4, 3 }, { 1, 5, 4 }, { 1, 2, 5 }
        };
        for (int face = 0; face < faces.GetLength(0); face++)
        {
            int a = firstVertex + faces[face, 0];
            int b = firstVertex + faces[face, 1];
            int c = firstVertex + faces[face, 2];
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
            triangles.Add(a);
            triangles.Add(c);
            triangles.Add(b);
        }
    }

    private static Color LocationColor(int index)
    {
        Color[] colors =
        {
            new Color(0.75f, 0.56f, 0.28f),
            new Color(0.74f, 0.72f, 0.57f),
            new Color(0.52f, 0.56f, 0.59f),
            new Color(0.48f, 0.43f, 0.36f),
            new Color(0.68f, 0.64f, 0.5f),
            new Color(0.55f, 0.4f, 0.27f),
            new Color(0.82f, 0.76f, 0.55f),
            new Color(0.58f, 0.6f, 0.55f)
        };
        return colors[index % colors.Length];
    }

    private static void AppendCylinder(
        List<Vector3> vertices,
        List<Color> colors,
        List<int> triangles,
        Vector3 baseCenter,
        float radius,
        float height,
        int sides,
        Color color)
    {
        int firstVertex = vertices.Count;
        for (int ring = 0; ring < 2; ring++)
        {
            float y = baseCenter.y + (ring == 0 ? 0f : height);
            for (int side = 0; side < sides; side++)
            {
                float angle = side * Mathf.PI * 2f / sides;
                vertices.Add(new Vector3(
                    baseCenter.x + Mathf.Cos(angle) * radius,
                    y,
                    baseCenter.z + Mathf.Sin(angle) * radius));
                colors.Add(color);
            }
        }

        for (int side = 0; side < sides; side++)
        {
            int next = (side + 1) % sides;
            int bottomA = firstVertex + side;
            int bottomB = firstVertex + next;
            int topA = firstVertex + sides + side;
            int topB = firstVertex + sides + next;
            triangles.Add(bottomA);
            triangles.Add(topA);
            triangles.Add(bottomB);
            triangles.Add(bottomB);
            triangles.Add(topA);
            triangles.Add(topB);
        }
    }

    private static void AppendCone(
        List<Vector3> vertices,
        List<Color> colors,
        List<int> triangles,
        Vector3 baseCenter,
        float radius,
        float height,
        int sides,
        Color color)
    {
        int firstVertex = vertices.Count;
        for (int side = 0; side < sides; side++)
        {
            float angle = side * Mathf.PI * 2f / sides;
            vertices.Add(new Vector3(
                baseCenter.x + Mathf.Cos(angle) * radius,
                baseCenter.y,
                baseCenter.z + Mathf.Sin(angle) * radius));
            colors.Add(color);
        }

        int apexIndex = vertices.Count;
        vertices.Add(baseCenter + Vector3.up * height);
        colors.Add(color * 1.12f);
        for (int side = 0; side < sides; side++)
        {
            triangles.Add(firstVertex + side);
            triangles.Add(apexIndex);
            triangles.Add(firstVertex + (side + 1) % sides);
        }
    }

    private static float Range(System.Random random, float min, float max)
    {
        return min + (float)random.NextDouble() * (max - min);
    }

    private static int CreateRandomSeed()
    {
        return (int)(DateTime.UtcNow.Ticks % 1000000000L) + 1;
    }

    private static bool IsPointerOverMapUI(Vector2 mousePosition)
    {
        float guiY = Screen.height - mousePosition.y;
        return mousePosition.x <= 290f && guiY <= 320f;
    }

    private static void DestroyRuntimeObject(UnityEngine.Object target)
    {
        if (target == null)
            return;
        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }
}
