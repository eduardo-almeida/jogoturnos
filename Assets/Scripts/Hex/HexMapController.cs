using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class HexMapController : MonoBehaviour
{
    private const int SaveFormatVersion = 1;
    private const int MinimumMapSize = 4;
    private const int MaximumMapSize = 80;
    private const int MaximumElevation = 6;

    [SerializeField, Min(MinimumMapSize)] private int width = 24;
    [SerializeField, Min(MinimumMapSize)] private int height = 18;
    [SerializeField, Min(0.25f)] private float cellRadius = 1f;
    [SerializeField, Min(0.1f)] private float elevationStep = 0.32f;
    [SerializeField] private int seed;
    [SerializeField] private bool generateOnStart = true;

    private readonly Dictionary<HexCoordinates, HexCellData> cells = new Dictionary<HexCoordinates, HexCellData>();
    private readonly Dictionary<HexCoordinates, HexTile> tiles = new Dictionary<HexCoordinates, HexTile>();
    private readonly Dictionary<Collider, HexCoordinates> colliderLookup = new Dictionary<Collider, HexCoordinates>();
    private readonly List<HexCoordinates> currentPath = new List<HexCoordinates>();

    private Transform generatedRoot;
    private Transform featuresRoot;
    private Camera mapCamera;
    private HexMapCameraController cameraController;
    private Material terrainMaterial;
    private Material roadMaterial;
    private Material riverMaterial;
    private Material pathMaterial;
    private Material unitMaterial;
    private GameObject unitView;
    private HexCoordinates? unitCoordinates;
    private HexCoordinates? selectedCoordinates;
    private HexCoordinates? hoveredCoordinates;
    private HexCoordinates? roadStartCoordinates;
    private Coroutine unitMoveRoutine;
    private MaterialPropertyBlock propertyBlock;
    private HexEditMode editMode = HexEditMode.Select;
    private HexTerrainType brushTerrain = HexTerrainType.Grassland;
    private bool fogOfWarEnabled;
    private bool showCoordinates;
    private string statusMessage = "Mapa hexagonal pronto.";
    private float statusMessageUntil;

    private enum HexEditMode
    {
        Select,
        Paint,
        Raise,
        Lower,
        River,
        Road,
        MoveUnit,
        Explore
    }

    [Serializable]
    private sealed class HexMapSaveData
    {
        public int formatVersion;
        public int width;
        public int height;
        public int seed;
        public HexCellData[] cells;
    }

    private sealed class HexTile
    {
        public HexCellData data;
        public Transform transform;
        public Renderer renderer;
        public Collider collider;
        public Mesh mesh;
        public Color baseColor;
    }

    private void Start()
    {
        propertyBlock = new MaterialPropertyBlock();
        CreateMaterials();
        EnsurePresentationObjects();
        CreateGeneratedRoots();

        if (generateOnStart)
        {
            if (seed == 0)
                seed = CreateRandomSeed();
            GenerateMap();
        }
    }

    private void Update()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;

        UpdateHoveredCell(mouse);
        if (!mouse.leftButton.wasPressedThisFrame || IsPointerOverMapUI(mouse.position.ReadValue()))
            return;

        Ray ray = mapCamera.ScreenPointToRay(mouse.position.ReadValue());
        if (!Physics.Raycast(ray, out RaycastHit hit, 1000f))
            return;

        if (colliderLookup.TryGetValue(hit.collider, out HexCoordinates coordinates))
            HandleCellClick(coordinates);
    }

    private void OnDestroy()
    {
        DestroyRuntimeObject(terrainMaterial);
        DestroyRuntimeObject(roadMaterial);
        DestroyRuntimeObject(riverMaterial);
        DestroyRuntimeObject(pathMaterial);
        DestroyRuntimeObject(unitMaterial);
    }

    private void OnGUI()
    {
        GUILayout.BeginArea(new Rect(10f, 10f, 300f, 620f), GUI.skin.box);
        GUILayout.Label("MAPA HEXAGONAL");
        GUILayout.Label("Seed: " + seed + "   Células: " + cells.Count);

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Novo mapa"))
        {
            seed = CreateRandomSeed();
            GenerateMap();
        }
        if (GUILayout.Button("Salvar"))
            SaveMap();
        if (GUILayout.Button("Carregar"))
            LoadMap();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Largura -")) width = Mathf.Max(MinimumMapSize, width - 2);
        if (GUILayout.Button("Largura +")) width = Mathf.Min(MaximumMapSize, width + 2);
        if (GUILayout.Button("Altura -")) height = Mathf.Max(MinimumMapSize, height - 2);
        if (GUILayout.Button("Altura +")) height = Mathf.Min(MaximumMapSize, height + 2);
        GUILayout.EndHorizontal();
        if (GUILayout.Button("Gerar com tamanho atual"))
            GenerateMap();

        GUILayout.Space(6f);
        GUILayout.Label("Ferramentas");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Selecionar")) SetEditMode(HexEditMode.Select);
        if (GUILayout.Button("Pintar")) SetEditMode(HexEditMode.Paint);
        if (GUILayout.Button("Subir")) SetEditMode(HexEditMode.Raise);
        if (GUILayout.Button("Descer")) SetEditMode(HexEditMode.Lower);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Rio")) SetEditMode(HexEditMode.River);
        if (GUILayout.Button("Estrada")) SetEditMode(HexEditMode.Road);
        if (GUILayout.Button("Mover unidade")) SetEditMode(HexEditMode.MoveUnit);
        if (GUILayout.Button("Explorar")) SetEditMode(HexEditMode.Explore);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("< Terreno")) CycleBrushTerrain(-1);
        GUILayout.Label(TerrainName(brushTerrain), GUILayout.Width(100f));
        if (GUILayout.Button("Terreno >")) CycleBrushTerrain(1);
        GUILayout.EndHorizontal();

        bool newFogOfWarEnabled = GUILayout.Toggle(fogOfWarEnabled, "Ativar névoa de guerra");
        if (newFogOfWarEnabled != fogOfWarEnabled)
        {
            fogOfWarEnabled = newFogOfWarEnabled;
            if (fogOfWarEnabled)
            {
                foreach (HexCellData cell in cells.Values)
                {
                    cell.explored = false;
                    cell.visible = false;
                }
            }
            UpdateVisibility();
        }
        bool newShowCoordinates = GUILayout.Toggle(showCoordinates, "Mostrar coordenadas");
        if (newShowCoordinates != showCoordinates)
        {
            showCoordinates = newShowCoordinates;
            RefreshAllTiles();
        }
        if (GUILayout.Button("Revelar mapa"))
            RevealAllCells();
        if (GUILayout.Button("Criar / reposicionar unidade"))
            SpawnUnit(selectedCoordinates);

        GUILayout.Space(6f);
        GUILayout.Label("Modo: " + EditModeName(editMode));
        if (selectedCoordinates.HasValue)
        {
            HexCellData selected = cells[selectedCoordinates.Value];
            GUILayout.Label("Hex: " + selected.Coordinates + "  Altura: " + selected.elevation);
            GUILayout.Label("Terreno: " + TerrainName(selected.terrain));
            GUILayout.Label("Umidade: " + selected.moisture.ToString("0.00"));
        }
        if (Time.unscaledTime < statusMessageUntil || cells.Count == 0)
            GUILayout.Label(statusMessage);
        else
            GUILayout.Label("WASD mover câmera · Q/E girar · roda do mouse zoom");
        GUILayout.EndArea();
    }

    private void CreateMaterials()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        if (shader == null)
        {
            Debug.LogError("Não foi possível encontrar um shader compatível para renderizar o mapa hexagonal.");
            return;
        }

        terrainMaterial = new Material(shader) { name = "Hex Map Terrain Material" };
        roadMaterial = new Material(shader) { name = "Hex Map Road Material" };
        riverMaterial = new Material(shader) { name = "Hex Map River Material" };
        pathMaterial = new Material(shader) { name = "Hex Map Path Material" };
        unitMaterial = new Material(shader) { name = "Hex Map Unit Material" };
        SetMaterialColor(roadMaterial, new Color(0.31f, 0.25f, 0.18f));
        SetMaterialColor(riverMaterial, new Color(0.08f, 0.47f, 0.88f));
        SetMaterialColor(pathMaterial, new Color(1f, 0.88f, 0.1f));
        SetMaterialColor(unitMaterial, new Color(0.75f, 0.15f, 0.12f));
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
        mapCamera.backgroundColor = new Color(0.10f, 0.14f, 0.19f);
        mapCamera.nearClipPlane = 0.1f;
        mapCamera.farClipPlane = 1000f;
        cameraController = mapCamera.GetComponent<HexMapCameraController>();
        if (cameraController == null)
            cameraController = mapCamera.gameObject.AddComponent<HexMapCameraController>();

        Light directionalLight = FindFirstObjectByType<Light>();
        if (directionalLight == null)
        {
            GameObject lightObject = new GameObject("Hex Map Directional Light");
            directionalLight = lightObject.AddComponent<Light>();
            directionalLight.type = LightType.Directional;
            directionalLight.intensity = 1.15f;
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }
    }

    private void CreateGeneratedRoots()
    {
        if (generatedRoot != null)
            return;

        generatedRoot = new GameObject("Generated Hex Cells").transform;
        generatedRoot.SetParent(transform, false);
        featuresRoot = new GameObject("Generated Map Features").transform;
        featuresRoot.SetParent(transform, false);
    }

    private void GenerateMap()
    {
        width = Mathf.Clamp(width, MinimumMapSize, MaximumMapSize);
        height = Mathf.Clamp(height, MinimumMapSize, MaximumMapSize);
        cellRadius = Mathf.Max(0.25f, cellRadius);
        elevationStep = Mathf.Max(0.1f, elevationStep);

        ClearGeneratedObjects();
        cells.Clear();
        tiles.Clear();
        colliderLookup.Clear();
        currentPath.Clear();
        selectedCoordinates = null;
        hoveredCoordinates = null;
        roadStartCoordinates = null;
        unitCoordinates = null;

        for (int r = 0; r < height; r++)
        {
            for (int q = 0; q < width; q++)
            {
                HexCoordinates coordinates = new HexCoordinates(q, r);
                cells.Add(coordinates, GenerateCell(coordinates));
            }
        }

        GenerateRivers();
        BuildCellViews();
        BuildFeatures();
        UpdateVisibility();
        FrameCamera();
        SetStatus("Mapa gerado com seed " + seed + ".");
    }

    private HexCellData GenerateCell(HexCoordinates coordinates)
    {
        float u = width <= 1 ? 0.5f : (float)coordinates.q / (width - 1);
        float v = height <= 1 ? 0.5f : (float)coordinates.r / (height - 1);
        float edgeDistance = Mathf.Max(Mathf.Abs(u - 0.5f) * 2f, Mathf.Abs(v - 0.5f) * 2f);
        float islandBias = Mathf.Clamp01(1f - edgeDistance * 0.88f);

        float seedOffsetX = (seed % 10000) * 0.013f;
        float seedOffsetY = ((seed / 10000) % 10000) * 0.019f;
        float noiseX = coordinates.q * 0.105f + seedOffsetX;
        float noiseY = coordinates.r * 0.105f + seedOffsetY;
        float broadNoise = Mathf.PerlinNoise(noiseX, noiseY);
        float detailNoise = Mathf.PerlinNoise(noiseX * 2.7f + 41.3f, noiseY * 2.7f - 19.7f);
        float landValue = broadNoise * 0.62f + detailNoise * 0.16f + islandBias * 0.22f;

        float moisture = Mathf.PerlinNoise(noiseX * 1.7f + 187.4f, noiseY * 1.7f + 93.1f);
        int elevation;
        HexTerrainType terrain;
        if (landValue < 0.40f)
        {
            elevation = 0;
            terrain = HexTerrainType.DeepWater;
        }
        else if (landValue < 0.47f)
        {
            elevation = 1;
            terrain = HexTerrainType.Shore;
        }
        else
        {
            elevation = Mathf.Clamp(1 + Mathf.RoundToInt((landValue - 0.47f) / 0.53f * 5f), 1, MaximumElevation);
            terrain = ChooseLandTerrain(elevation, moisture);
        }

        return new HexCellData
        {
            q = coordinates.q,
            r = coordinates.r,
            elevation = elevation,
            moisture = moisture,
            terrain = terrain,
            explored = !fogOfWarEnabled,
            visible = !fogOfWarEnabled
        };
    }

    private static HexTerrainType ChooseLandTerrain(int elevation, float moisture)
    {
        if (elevation >= 6)
            return HexTerrainType.Snow;
        if (elevation >= 5)
            return HexTerrainType.Mountain;
        if (moisture < 0.25f)
            return HexTerrainType.Desert;
        if (moisture > 0.57f)
            return HexTerrainType.Forest;
        return HexTerrainType.Grassland;
    }

    private void GenerateRivers()
    {
        List<HexCellData> sources = new List<HexCellData>();
        foreach (HexCellData cell in cells.Values)
        {
            if (cell.elevation >= 4 && cell.terrain != HexTerrainType.Snow && cell.moisture > 0.42f)
                sources.Add(cell);
        }

        System.Random random = new System.Random(seed);
        int riverCount = Mathf.Max(1, width * height / 95);
        for (int i = 0; i < riverCount && sources.Count > 0; i++)
        {
            HexCellData source = sources[random.Next(sources.Count)];
            CreateRiverFrom(source.Coordinates);
            sources.Remove(source);
        }
    }

    private void BuildCellViews()
    {
        CreateGeneratedRoots();
        foreach (HexCellData cell in cells.Values)
            CreateTile(cell);

        BuildEdgeFeatures();
        RefreshAllTiles();
    }

    private void CreateTile(HexCellData cell)
    {
        GameObject tileObject = new GameObject("Hex " + cell.q + ", " + cell.r);
        tileObject.transform.SetParent(generatedRoot, false);
        tileObject.transform.localPosition = cell.Coordinates.ToWorldPosition(cellRadius) +
                                            Vector3.up * GetSurfaceHeight(cell);

        Mesh mesh = BuildCellMesh(cell);
        MeshFilter meshFilter = tileObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = mesh;
        MeshRenderer meshRenderer = tileObject.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = terrainMaterial;
        MeshCollider meshCollider = tileObject.AddComponent<MeshCollider>();
        meshCollider.sharedMesh = mesh;

        HexTile tile = new HexTile
        {
            data = cell,
            transform = tileObject.transform,
            renderer = meshRenderer,
            collider = meshCollider,
            mesh = mesh,
            baseColor = TerrainColor(cell)
        };
        tiles.Add(cell.Coordinates, tile);
        colliderLookup.Add(meshCollider, cell.Coordinates);
    }

    private Mesh BuildCellMesh(HexCellData cell)
    {
        List<Vector3> vertices = new List<Vector3>(32);
        List<int> triangles = new List<int>(48);
        float[] cornerX = new float[6];
        float[] cornerZ = new float[6];

        for (int i = 0; i < 6; i++)
        {
            float angle = (30f + 60f * i) * Mathf.Deg2Rad;
            cornerX[i] = Mathf.Cos(angle) * cellRadius;
            cornerZ[i] = Mathf.Sin(angle) * cellRadius;
        }

        vertices.Add(Vector3.zero);
        for (int i = 0; i < 6; i++)
            vertices.Add(new Vector3(cornerX[i], 0f, cornerZ[i]));

        for (int i = 0; i < 6; i++)
        {
            triangles.Add(0);
            triangles.Add((i + 1) % 6 + 1);
            triangles.Add(i + 1);
        }

        float currentHeight = GetSurfaceHeight(cell);
        for (int edge = 0; edge < 6; edge++)
        {
            HexCoordinates neighborCoordinates = cell.Coordinates.GetNeighbor(edge);
            float bottomY = -0.3f;
            if (cells.TryGetValue(neighborCoordinates, out HexCellData neighbor))
            {
                float neighborHeight = GetSurfaceHeight(neighbor);
                if (neighborHeight >= currentHeight - 0.001f)
                    continue;
                bottomY = neighborHeight - currentHeight;
            }

            int first = vertices.Count;
            int next = (edge + 1) % 6;
            vertices.Add(new Vector3(cornerX[edge], 0f, cornerZ[edge]));
            vertices.Add(new Vector3(cornerX[next], 0f, cornerZ[next]));
            vertices.Add(new Vector3(cornerX[next], bottomY, cornerZ[next]));
            vertices.Add(new Vector3(cornerX[edge], bottomY, cornerZ[edge]));
            triangles.Add(first);
            triangles.Add(first + 1);
            triangles.Add(first + 2);
            triangles.Add(first);
            triangles.Add(first + 2);
            triangles.Add(first + 3);
        }

        Mesh mesh = new Mesh { name = "Hex Cell Mesh" };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private void BuildFeatures()
    {
        CreateGeneratedRoots();
        System.Random random = new System.Random(seed ^ 0x51F15E);

        foreach (HexTile tile in tiles.Values)
        {
            HexCellData cell = tile.data;
            Vector3 center = tile.transform.position;

            if (cell.terrain == HexTerrainType.Forest && random.NextDouble() < 0.26)
                CreateTree(center, random);
            else if (cell.terrain == HexTerrainType.Mountain && random.NextDouble() < 0.16)
                CreateRock(center, random);
        }
    }

    private void CreateTree(Vector3 position, System.Random random)
    {
        float scale = 0.68f + (float)random.NextDouble() * 0.48f;
        GameObject trunk = CreatePrimitiveFeature(PrimitiveType.Cylinder, "Tree Trunk", position,
            new Vector3(0.13f, 0.32f, 0.13f) * scale, new Color(0.32f, 0.19f, 0.09f));
        trunk.transform.position += Vector3.up * (0.32f * scale);
        GameObject crown = CreatePrimitiveFeature(PrimitiveType.Sphere, "Tree Crown", position,
            new Vector3(0.68f, 0.72f, 0.68f) * scale, new Color(0.12f, 0.36f, 0.18f));
        crown.transform.position += Vector3.up * (0.88f * scale);
    }

    private void CreateRock(Vector3 position, System.Random random)
    {
        float scale = 0.34f + (float)random.NextDouble() * 0.45f;
        GameObject rock = CreatePrimitiveFeature(PrimitiveType.Cube, "Mountain Rock", position,
            new Vector3(scale, scale * 0.75f, scale), new Color(0.43f, 0.44f, 0.46f));
        rock.transform.position += Vector3.up * (scale * 0.35f);
        rock.transform.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
    }

    private GameObject CreatePrimitiveFeature(PrimitiveType type, string featureName, Vector3 position, Vector3 scale, Color color)
    {
        GameObject feature = GameObject.CreatePrimitive(type);
        feature.name = featureName;
        feature.transform.SetParent(featuresRoot, true);
        feature.transform.position = position;
        feature.transform.localScale = scale;
        Collider featureCollider = feature.GetComponent<Collider>();
        if (featureCollider != null)
            featureCollider.enabled = false;

        Renderer featureRenderer = feature.GetComponent<Renderer>();
        featureRenderer.sharedMaterial = terrainMaterial;
        SetRendererColor(featureRenderer, color);
        return feature;
    }

    private void BuildEdgeFeatures()
    {
        foreach (LineRenderer existingLine in featuresRoot.GetComponentsInChildren<LineRenderer>())
            DestroyRuntimeObject(existingLine.gameObject);

        foreach (HexTile tile in tiles.Values)
        {
            for (int direction = 0; direction < 6; direction++)
            {
                HexCoordinates neighborCoordinates = tile.data.Coordinates.GetNeighbor(direction);
                if (!cells.TryGetValue(neighborCoordinates, out HexCellData neighbor) ||
                    !IsBefore(tile.data.Coordinates, neighborCoordinates))
                    continue;

                if (tile.data.HasRoad(direction) && neighbor.HasRoad((direction + 3) % 6))
                    CreateLine("Road", RoadMaterial(), tile.transform.position + Vector3.up * 0.065f,
                        tiles[neighborCoordinates].transform.position + Vector3.up * 0.065f, 0.09f);

                if (tile.data.HasRiver(direction) && neighbor.HasRiver((direction + 3) % 6))
                    CreateLine("River", RiverMaterial(), tile.transform.position + Vector3.up * 0.10f,
                        tiles[neighborCoordinates].transform.position + Vector3.up * 0.10f, 0.13f);
            }
        }

        if (currentPath.Count > 1)
        {
            for (int i = 1; i < currentPath.Count; i++)
            {
                if (tiles.TryGetValue(currentPath[i - 1], out HexTile from) &&
                    tiles.TryGetValue(currentPath[i], out HexTile to))
                {
                    CreateLine("Path", PathMaterial(), from.transform.position + Vector3.up * 0.17f,
                        to.transform.position + Vector3.up * 0.17f, 0.055f);
                }
            }
        }
    }

    private void CreateLine(string lineName, Material lineMaterial, Vector3 start, Vector3 end, float lineWidth)
    {
        GameObject lineObject = new GameObject(lineName);
        lineObject.transform.SetParent(featuresRoot, true);
        LineRenderer line = lineObject.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.SetPosition(0, start);
        line.SetPosition(1, end);
        line.startWidth = lineWidth;
        line.endWidth = lineWidth;
        line.sharedMaterial = lineMaterial;
        line.numCapVertices = 2;
    }

    private void HandleCellClick(HexCoordinates coordinates)
    {
        if (!cells.TryGetValue(coordinates, out HexCellData cell))
            return;

        HexCoordinates? previousSelection = selectedCoordinates;
        selectedCoordinates = coordinates;

        switch (editMode)
        {
            case HexEditMode.Paint:
                PaintCell(cell);
                RebuildCellViews();
                break;
            case HexEditMode.Raise:
                ChangeElevation(cell, 1);
                RebuildCellViews();
                break;
            case HexEditMode.Lower:
                ChangeElevation(cell, -1);
                RebuildCellViews();
                break;
            case HexEditMode.River:
                CreateRiverFrom(coordinates);
                RebuildCellViews();
                break;
            case HexEditMode.Road:
                HandleRoadCellClick(coordinates);
                RebuildCellViews();
                break;
            case HexEditMode.MoveUnit:
                if (unitView == null)
                    SpawnUnit(previousSelection ?? coordinates);
                else
                    MoveUnitTo(coordinates);
                break;
            case HexEditMode.Explore:
                RevealAround(coordinates, 3);
                break;
            default:
                break;
        }

        RefreshAllTiles();
        SetStatus("Selecionado: " + cell.Coordinates + " · " + TerrainName(cell.terrain));
    }

    private void PaintCell(HexCellData cell)
    {
        cell.terrain = brushTerrain;
        if (brushTerrain == HexTerrainType.DeepWater)
            cell.elevation = 0;
        else if (brushTerrain == HexTerrainType.Shore)
            cell.elevation = 1;
        else if (brushTerrain == HexTerrainType.Mountain)
            cell.elevation = Mathf.Max(cell.elevation, 5);
        else if (brushTerrain == HexTerrainType.Snow)
            cell.elevation = MaximumElevation;
        else
            cell.elevation = Mathf.Max(cell.elevation, 1);
    }

    private void ChangeElevation(HexCellData cell, int delta)
    {
        cell.elevation = Mathf.Clamp(cell.elevation + delta, 0, MaximumElevation);
        if (cell.elevation == 0)
            cell.terrain = HexTerrainType.DeepWater;
        else if (cell.terrain == HexTerrainType.DeepWater)
            cell.terrain = HexTerrainType.Shore;
        else if (cell.elevation >= MaximumElevation)
            cell.terrain = HexTerrainType.Snow;
        else if (cell.terrain == HexTerrainType.Snow)
            cell.terrain = HexTerrainType.Mountain;
    }

    private void HandleRoadCellClick(HexCoordinates coordinates)
    {
        if (!roadStartCoordinates.HasValue)
        {
            roadStartCoordinates = coordinates;
            SetStatus("Estrada: selecione o hex de destino.");
            return;
        }

        List<HexCoordinates> roadPath = FindPath(roadStartCoordinates.Value, coordinates);
        if (roadPath == null || roadPath.Count < 2)
        {
            SetStatus("Não há caminho terrestre entre esses hexágonos.");
            roadStartCoordinates = coordinates;
            return;
        }

        for (int i = 1; i < roadPath.Count; i++)
            SetEdgeConnection(roadPath[i - 1], roadPath[i], true, false);

        roadStartCoordinates = null;
        SetStatus("Estrada criada.");
    }

    private void CreateRiverFrom(HexCoordinates sourceCoordinates)
    {
        if (!cells.TryGetValue(sourceCoordinates, out HexCellData current) ||
            current.terrain == HexTerrainType.DeepWater || current.terrain == HexTerrainType.Shore)
        {
            SetStatus("Escolha um hexágono terrestre para iniciar o rio.");
            return;
        }

        HashSet<HexCoordinates> visited = new HashSet<HexCoordinates> { sourceCoordinates };
        for (int step = 0; step < cells.Count; step++)
        {
            HexCoordinates bestNeighborCoordinates = default;
            HexCellData bestNeighbor = null;
            int bestElevation = int.MaxValue;

            for (int direction = 0; direction < 6; direction++)
            {
                HexCoordinates neighborCoordinates = current.Coordinates.GetNeighbor(direction);
                if (!cells.TryGetValue(neighborCoordinates, out HexCellData neighbor) ||
                    visited.Contains(neighborCoordinates))
                    continue;

                int effectiveElevation = neighbor.terrain == HexTerrainType.DeepWater ? -1 : neighbor.elevation;
                if (effectiveElevation >= current.elevation)
                    continue;
                if (effectiveElevation < bestElevation)
                {
                    bestElevation = effectiveElevation;
                    bestNeighbor = neighbor;
                    bestNeighborCoordinates = neighborCoordinates;
                }
            }

            if (bestNeighbor == null)
                break;

            SetEdgeConnection(current.Coordinates, bestNeighborCoordinates, false, true);
            visited.Add(bestNeighborCoordinates);
            current = bestNeighbor;

            if (current.terrain == HexTerrainType.DeepWater || current.terrain == HexTerrainType.Shore)
                break;
        }
    }

    private void SetEdgeConnection(HexCoordinates from, HexCoordinates to, bool road, bool river)
    {
        if (!cells.TryGetValue(from, out HexCellData fromCell) ||
            !cells.TryGetValue(to, out HexCellData toCell))
            return;

        int direction = GetDirection(from, to);
        if (direction < 0)
            return;

        if (road)
        {
            fromCell.SetRoad(direction, true);
            toCell.SetRoad((direction + 3) % 6, true);
        }
        if (river)
        {
            fromCell.SetRiver(direction, true);
            toCell.SetRiver((direction + 3) % 6, true);
        }
    }

    private static int GetDirection(HexCoordinates from, HexCoordinates to)
    {
        for (int direction = 0; direction < 6; direction++)
        {
            if (from.GetNeighbor(direction) == to)
                return direction;
        }
        return -1;
    }

    private List<HexCoordinates> FindPath(HexCoordinates start, HexCoordinates destination)
    {
        if (!cells.ContainsKey(start) || !cells.ContainsKey(destination) ||
            !IsWalkable(cells[destination]))
            return null;

        List<HexCoordinates> open = new List<HexCoordinates> { start };
        HashSet<HexCoordinates> closed = new HashSet<HexCoordinates>();
        Dictionary<HexCoordinates, int> gCosts = new Dictionary<HexCoordinates, int> { [start] = 0 };
        Dictionary<HexCoordinates, HexCoordinates> cameFrom = new Dictionary<HexCoordinates, HexCoordinates>();

        while (open.Count > 0)
        {
            int lowestIndex = 0;
            int lowestScore = int.MaxValue;
            for (int i = 0; i < open.Count; i++)
            {
                int score = gCosts[open[i]] + open[i].DistanceTo(destination) * 10;
                if (score < lowestScore)
                {
                    lowestIndex = i;
                    lowestScore = score;
                }
            }

            HexCoordinates current = open[lowestIndex];
            open.RemoveAt(lowestIndex);
            if (current == destination)
                return ReconstructPath(cameFrom, current);
            closed.Add(current);

            for (int direction = 0; direction < 6; direction++)
            {
                HexCoordinates neighborCoordinates = current.GetNeighbor(direction);
                if (closed.Contains(neighborCoordinates) ||
                    !cells.TryGetValue(neighborCoordinates, out HexCellData neighbor) ||
                    !IsWalkable(neighbor))
                    continue;

                int elevationCost = Mathf.Abs(cells[current].elevation - neighbor.elevation) * 5;
                int terrainCost = neighbor.terrain == HexTerrainType.Mountain ? 18 :
                    neighbor.terrain == HexTerrainType.Forest ? 14 : 10;
                int roadCost = cells[current].HasRoad(direction) && neighbor.HasRoad((direction + 3) % 6) ? 5 : 0;
                int tentativeCost = gCosts[current] + elevationCost + terrainCost - roadCost;

                if (gCosts.TryGetValue(neighborCoordinates, out int oldCost) && tentativeCost >= oldCost)
                    continue;

                cameFrom[neighborCoordinates] = current;
                gCosts[neighborCoordinates] = tentativeCost;
                if (!open.Contains(neighborCoordinates))
                    open.Add(neighborCoordinates);
            }
        }

        return null;
    }

    private static List<HexCoordinates> ReconstructPath(
        Dictionary<HexCoordinates, HexCoordinates> cameFrom,
        HexCoordinates current)
    {
        List<HexCoordinates> path = new List<HexCoordinates> { current };
        while (cameFrom.TryGetValue(current, out HexCoordinates previous))
        {
            current = previous;
            path.Add(current);
        }
        path.Reverse();
        return path;
    }

    private static bool IsWalkable(HexCellData cell)
    {
        return cell.terrain != HexTerrainType.DeepWater && cell.terrain != HexTerrainType.Shore;
    }

    private void MoveUnitTo(HexCoordinates destination)
    {
        if (!unitCoordinates.HasValue)
        {
            SpawnUnit(selectedCoordinates);
            return;
        }

        List<HexCoordinates> path = FindPath(unitCoordinates.Value, destination);
        if (path == null || path.Count < 2)
        {
            SetStatus("Não foi encontrado um caminho caminhável.");
            return;
        }

        currentPath.Clear();
        currentPath.AddRange(path);
        BuildEdgeFeatures();
        if (unitMoveRoutine != null)
            StopCoroutine(unitMoveRoutine);
        unitMoveRoutine = StartCoroutine(AnimateUnitAlongPath(path));
    }

    private IEnumerator AnimateUnitAlongPath(List<HexCoordinates> path)
    {
        for (int i = 1; i < path.Count; i++)
        {
            Vector3 from = GetUnitPosition(path[i - 1]);
            Vector3 to = GetUnitPosition(path[i]);
            float elapsed = 0f;
            const float duration = 0.18f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                unitView.transform.position = Vector3.Lerp(from, to, elapsed / duration);
                yield return null;
            }
            unitCoordinates = path[i];
            UpdateVisibility();
        }

        unitMoveRoutine = null;
        SetStatus("Unidade chegou ao destino.");
    }

    private void SpawnUnit(HexCoordinates? requestedCoordinates)
    {
        HexCoordinates coordinates = requestedCoordinates.HasValue && cells.ContainsKey(requestedCoordinates.Value)
            ? requestedCoordinates.Value
            : FindNearestWalkableCell();

        if (!cells.TryGetValue(coordinates, out HexCellData cell) || !IsWalkable(cell))
        {
            coordinates = FindNearestWalkableCell();
            cell = cells[coordinates];
        }

        if (unitView == null)
        {
            unitView = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            unitView.name = "Hex Map Unit";
            Collider unitCollider = unitView.GetComponent<Collider>();
            if (unitCollider != null)
                unitCollider.enabled = false;
            unitView.GetComponent<Renderer>().sharedMaterial = unitMaterial;
        }

        unitCoordinates = coordinates;
        unitView.transform.localScale = new Vector3(cellRadius * 0.42f, 0.72f, cellRadius * 0.42f);
        unitView.transform.position = GetUnitPosition(coordinates);
        UpdateVisibility();
        SetStatus("Unidade posicionada em " + coordinates + ".");
    }

    private HexCoordinates FindNearestWalkableCell()
    {
        HexCoordinates center = new HexCoordinates(width / 2, height / 2);
        HexCoordinates nearest = center;
        int nearestDistance = int.MaxValue;
        foreach (HexCellData cell in cells.Values)
        {
            if (!IsWalkable(cell))
                continue;
            int distance = cell.Coordinates.DistanceTo(center);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = cell.Coordinates;
            }
        }
        return nearest;
    }

    private Vector3 GetUnitPosition(HexCoordinates coordinates)
    {
        Vector3 position = GetWorldPosition(coordinates);
        position.y += cellRadius * 0.72f;
        return position;
    }

    private void UpdateVisibility()
    {
        if (!fogOfWarEnabled)
        {
            foreach (HexCellData cell in cells.Values)
            {
                cell.visible = true;
                cell.explored = true;
            }
            RefreshAllTiles();
            return;
        }

        foreach (HexCellData cell in cells.Values)
            cell.visible = false;

        if (unitCoordinates.HasValue)
            RevealAround(unitCoordinates.Value, 4);
        if (selectedCoordinates.HasValue)
            RevealAround(selectedCoordinates.Value, 1);

        RefreshAllTiles();
    }

    private void RevealAround(HexCoordinates center, int radius)
    {
        foreach (HexCellData cell in cells.Values)
        {
            if (cell.Coordinates.DistanceTo(center) <= radius)
            {
                cell.visible = true;
                cell.explored = true;
            }
        }
        RefreshAllTiles();
    }

    private void RevealAllCells()
    {
        foreach (HexCellData cell in cells.Values)
        {
            cell.explored = true;
            cell.visible = true;
        }
        RefreshAllTiles();
        SetStatus("Todo o mapa foi revelado.");
    }

    private void SaveMap()
    {
        try
        {
            HexMapSaveData saveData = new HexMapSaveData
            {
                formatVersion = SaveFormatVersion,
                width = width,
                height = height,
                seed = seed,
                cells = new List<HexCellData>(cells.Values).ToArray()
            };
            File.WriteAllText(GetSavePath(), JsonUtility.ToJson(saveData, true));
            SetStatus("Mapa salvo em " + GetSavePath());
        }
        catch (IOException exception)
        {
            ReportMapFileError("salvar", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            ReportMapFileError("salvar", exception);
        }
        catch (ArgumentException exception)
        {
            ReportMapFileError("salvar", exception);
        }
        catch (NotSupportedException exception)
        {
            ReportMapFileError("salvar", exception);
        }
    }

    private void LoadMap()
    {
        string path = GetSavePath();
        if (!File.Exists(path))
        {
            SetStatus("Ainda não existe um mapa salvo.");
            return;
        }

        try
        {
            HexMapSaveData saveData = JsonUtility.FromJson<HexMapSaveData>(File.ReadAllText(path));
            if (saveData == null || saveData.formatVersion != SaveFormatVersion)
                throw new InvalidDataException("Versão ou formato de arquivo de mapa não reconhecido.");
            if (saveData.width < MinimumMapSize || saveData.width > MaximumMapSize ||
                saveData.height < MinimumMapSize || saveData.height > MaximumMapSize ||
                saveData.cells == null || saveData.cells.Length != saveData.width * saveData.height)
                throw new InvalidDataException("Dimensões ou dados de células inválidos.");

            Dictionary<HexCoordinates, HexCellData> loadedCells =
                new Dictionary<HexCoordinates, HexCellData>(saveData.cells.Length);
            foreach (HexCellData cell in saveData.cells)
            {
                if (cell == null || cell.q < 0 || cell.q >= saveData.width || cell.r < 0 || cell.r >= saveData.height ||
                    !Enum.IsDefined(typeof(HexTerrainType), cell.terrain) ||
                    cell.elevation < 0 || cell.elevation > MaximumElevation ||
                    float.IsNaN(cell.moisture) || float.IsInfinity(cell.moisture) ||
                    cell.moisture < 0f || cell.moisture > 1f ||
                    cell.roadEdges < 0 || (cell.roadEdges & ~0x3f) != 0 ||
                    cell.riverEdges < 0 || (cell.riverEdges & ~0x3f) != 0 ||
                    loadedCells.ContainsKey(cell.Coordinates))
                    throw new InvalidDataException("Uma célula do arquivo salvo é inválida.");
                cell.visible = false;
                loadedCells.Add(cell.Coordinates, cell);
            }

            foreach (HexCellData cell in loadedCells.Values)
            {
                for (int direction = 0; direction < 6; direction++)
                {
                    if (!loadedCells.TryGetValue(cell.Coordinates.GetNeighbor(direction), out HexCellData neighbor))
                        continue;
                    if (cell.HasRoad(direction) != neighbor.HasRoad((direction + 3) % 6) ||
                        cell.HasRiver(direction) != neighbor.HasRiver((direction + 3) % 6))
                        throw new InvalidDataException("As conexões entre hexágonos não são recíprocas.");
                }
            }

            width = saveData.width;
            height = saveData.height;
            seed = saveData.seed;
            cells.Clear();
            foreach (KeyValuePair<HexCoordinates, HexCellData> pair in loadedCells)
                cells.Add(pair.Key, pair.Value);

            ClearGeneratedObjects();
            tiles.Clear();
            colliderLookup.Clear();
            currentPath.Clear();
            selectedCoordinates = null;
            roadStartCoordinates = null;
            BuildCellViews();
            BuildFeatures();
            UpdateVisibility();
            FrameCamera();
            SetStatus("Mapa salvo carregado.");
        }
        catch (IOException exception)
        {
            ReportMapFileError("carregar", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            ReportMapFileError("carregar", exception);
        }
        catch (ArgumentException exception)
        {
            ReportMapFileError("carregar", exception);
        }
        catch (InvalidDataException exception)
        {
            ReportMapFileError("carregar", exception);
        }
        catch (NotSupportedException exception)
        {
            ReportMapFileError("carregar", exception);
        }
    }

    private void ReportMapFileError(string operation, Exception exception)
    {
        Debug.LogError("Falha ao " + operation + " o mapa hexagonal: " + exception);
        SetStatus("Erro ao " + operation + " mapa. Consulte o Console.");
    }

    private static string GetSavePath()
    {
        return Path.Combine(Application.persistentDataPath, "hex-map-save.json");
    }

    private void RebuildCellViews()
    {
        ClearGeneratedObjects();
        tiles.Clear();
        colliderLookup.Clear();
        BuildCellViews();
        BuildFeatures();
        UpdateVisibility();
    }

    private void ClearGeneratedObjects()
    {
        if (unitMoveRoutine != null)
        {
            StopCoroutine(unitMoveRoutine);
            unitMoveRoutine = null;
        }

        if (unitView != null)
        {
            Destroy(unitView);
            unitView = null;
        }

        foreach (HexTile tile in tiles.Values)
            DestroyRuntimeObject(tile.mesh);

        if (generatedRoot != null)
            DestroyRuntimeObject(generatedRoot.gameObject);
        if (featuresRoot != null)
            DestroyRuntimeObject(featuresRoot.gameObject);

        generatedRoot = null;
        featuresRoot = null;
        CreateGeneratedRoots();
    }

    private void RefreshAllTiles()
    {
        foreach (KeyValuePair<HexCoordinates, HexTile> pair in tiles)
            RefreshTile(pair.Key, pair.Value);
    }

    private void RefreshTile(HexCoordinates coordinates, HexTile tile)
    {
        Color color = tile.baseColor;
        if (fogOfWarEnabled)
        {
            if (!tile.data.explored)
                color = new Color(0.025f, 0.035f, 0.05f);
            else if (!tile.data.visible)
                color *= 0.32f;
        }
        if (selectedCoordinates.HasValue && selectedCoordinates.Value == coordinates)
            color = Color.Lerp(color, new Color(1f, 0.84f, 0.18f), 0.42f);
        else if (hoveredCoordinates.HasValue && hoveredCoordinates.Value == coordinates)
            color = Color.Lerp(color, Color.white, 0.22f);

        SetRendererColor(tile.renderer, color);
        tile.transform.name = showCoordinates
            ? "Hex " + coordinates + " · " + TerrainName(tile.data.terrain)
            : "Hex " + coordinates.q + ", " + coordinates.r;
    }

    private Color TerrainColor(HexCellData cell)
    {
        Color color;
        switch (cell.terrain)
        {
            case HexTerrainType.DeepWater: color = new Color(0.07f, 0.24f, 0.43f); break;
            case HexTerrainType.Shore: color = new Color(0.76f, 0.69f, 0.43f); break;
            case HexTerrainType.Forest: color = new Color(0.18f, 0.42f, 0.22f); break;
            case HexTerrainType.Desert: color = new Color(0.75f, 0.56f, 0.31f); break;
            case HexTerrainType.Mountain: color = new Color(0.43f, 0.45f, 0.47f); break;
            case HexTerrainType.Snow: color = new Color(0.83f, 0.88f, 0.92f); break;
            default: color = new Color(0.37f, 0.59f, 0.31f); break;
        }

        if (cell.terrain != HexTerrainType.DeepWater && cell.terrain != HexTerrainType.Shore)
            color *= 0.86f + cell.elevation * 0.025f;
        return color;
    }

    private float GetSurfaceHeight(HexCellData cell)
    {
        if (cell.terrain == HexTerrainType.DeepWater || cell.terrain == HexTerrainType.Shore)
            return elevationStep * 0.5f;
        return cell.elevation * elevationStep;
    }

    private Vector3 GetWorldPosition(HexCoordinates coordinates)
    {
        Vector3 world = coordinates.ToWorldPosition(cellRadius);
        world.y = GetSurfaceHeight(cells[coordinates]);
        return transform.TransformPoint(world);
    }

    private void FrameCamera()
    {
        if (cameraController == null || cells.Count == 0)
            return;

        Vector3 first = new HexCoordinates(0, 0).ToWorldPosition(cellRadius);
        Vector3 last = new HexCoordinates(width - 1, height - 1).ToWorldPosition(cellRadius);
        Vector3 center = transform.TransformPoint((first + last) * 0.5f);
        float zoom = Mathf.Max(height * cellRadius * 0.95f, width * cellRadius * 0.78f);
        cameraController.Initialize(mapCamera, center, zoom);
    }

    private void UpdateHoveredCell(Mouse mouse)
    {
        if (mapCamera == null)
            return;

        HexCoordinates? newHovered = null;
        Vector2 mousePosition = mouse.position.ReadValue();
        if (!IsPointerOverMapUI(mousePosition))
        {
            Ray ray = mapCamera.ScreenPointToRay(mousePosition);
            if (Physics.Raycast(ray, out RaycastHit hit, 1000f) &&
                colliderLookup.TryGetValue(hit.collider, out HexCoordinates coordinates))
                newHovered = coordinates;
        }

        if (newHovered == hoveredCoordinates)
            return;

        if (hoveredCoordinates.HasValue && tiles.TryGetValue(hoveredCoordinates.Value, out HexTile previous))
            RefreshTile(hoveredCoordinates.Value, previous);

        hoveredCoordinates = newHovered;
        if (hoveredCoordinates.HasValue && tiles.TryGetValue(hoveredCoordinates.Value, out HexTile current))
            RefreshTile(hoveredCoordinates.Value, current);
    }

    private static bool IsPointerOverMapUI(Vector2 mousePosition)
    {
        float guiY = Screen.height - mousePosition.y;
        return mousePosition.x <= 320f && guiY <= 640f;
    }

    private void SetRendererColor(Renderer targetRenderer, Color color)
    {
        if (targetRenderer == null)
            return;

        if (propertyBlock == null)
            propertyBlock = new MaterialPropertyBlock();
        targetRenderer.GetPropertyBlock(propertyBlock);
        propertyBlock.SetColor("_BaseColor", color);
        propertyBlock.SetColor("_Color", color);
        targetRenderer.SetPropertyBlock(propertyBlock);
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

    private Material RoadMaterial() => roadMaterial != null ? roadMaterial : terrainMaterial;
    private Material RiverMaterial() => riverMaterial != null ? riverMaterial : terrainMaterial;
    private Material PathMaterial() => pathMaterial != null ? pathMaterial : terrainMaterial;

    private void SetEditMode(HexEditMode mode)
    {
        editMode = mode;
        roadStartCoordinates = null;
        SetStatus("Ferramenta ativa: " + EditModeName(mode) + ".");
    }

    private void CycleBrushTerrain(int direction)
    {
        int terrainCount = Enum.GetValues(typeof(HexTerrainType)).Length;
        brushTerrain = (HexTerrainType)(((int)brushTerrain + direction + terrainCount) % terrainCount);
    }

    private void SetStatus(string message)
    {
        statusMessage = message;
        statusMessageUntil = Time.unscaledTime + 7f;
    }

    private static string TerrainName(HexTerrainType terrain)
    {
        switch (terrain)
        {
            case HexTerrainType.DeepWater: return "Oceano";
            case HexTerrainType.Shore: return "Costa";
            case HexTerrainType.Grassland: return "Planície";
            case HexTerrainType.Forest: return "Floresta";
            case HexTerrainType.Desert: return "Deserto";
            case HexTerrainType.Mountain: return "Montanha";
            case HexTerrainType.Snow: return "Neve";
            default: return terrain.ToString();
        }
    }

    private static string EditModeName(HexEditMode mode)
    {
        switch (mode)
        {
            case HexEditMode.Paint: return "Pintar terreno";
            case HexEditMode.Raise: return "Elevar";
            case HexEditMode.Lower: return "Abaixar";
            case HexEditMode.River: return "Criar rio";
            case HexEditMode.Road: return "Criar estrada";
            case HexEditMode.MoveUnit: return "Movimentar unidade";
            case HexEditMode.Explore: return "Explorar";
            default: return "Selecionar";
        }
    }

    private static int CreateRandomSeed()
    {
        return (int)(DateTime.UtcNow.Ticks % 1000000000L) + 1;
    }

    private static bool IsBefore(HexCoordinates a, HexCoordinates b)
    {
        return a.r < b.r || (a.r == b.r && a.q < b.q);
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
