using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class WorldMapController : MonoBehaviour
{
    [SerializeField, Min(60f)] private float worldWidth = 120f;
    [SerializeField, Min(50f)] private float worldDepth = 90f;
    [SerializeField, Range(40, 220)] private int terrainResolution = 140;
    [SerializeField] private int seed;
    [SerializeField] private Shader vertexColorShader;

    private const float OceanHeight = -0.18f;
    private const float CoastHeight = 0.04f;

    private readonly List<WorldLocation> locations = new List<WorldLocation>();
    private readonly List<RoadConnection> roadConnections = new List<RoadConnection>();
    private readonly Dictionary<Collider, WorldLocation> locationByCollider = new Dictionary<Collider, WorldLocation>();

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
    private Material partyMaterial;
    private MaterialPropertyBlock propertyBlock;
    private GameObject partyMarker;
    private WorldLocation selectedLocation;
    private WorldLocation partyLocation;
    private Coroutine partyMovement;
    private Vector3 cameraPivot;
    private float cameraYaw = 35f;
    private float cameraZoom = 62f;
    private string statusMessage = "Mundo gerado.";
    private float statusMessageUntil;

    private enum Biome
    {
        Ocean,
        Coast,
        Plains,
        Forest,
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

    private sealed class RoadConnection
    {
        public WorldLocation from;
        public WorldLocation to;
        public List<Vector2> points;
    }

    private void Start()
    {
        propertyBlock = new MaterialPropertyBlock();
        CreateMaterials();
        EnsurePresentationObjects();
        GenerateWorld();
    }

    private void Update()
    {
        UpdateCameraControls();

        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame ||
            IsPointerOverMapUI(mouse.position.ReadValue()) || mapCamera == null)
            return;

        Ray ray = mapCamera.ScreenPointToRay(mouse.position.ReadValue());
        if (!Physics.Raycast(ray, out RaycastHit hit, 1000f))
            return;

        if (locationByCollider.TryGetValue(hit.collider, out WorldLocation location))
        {
            SelectLocation(location);
            return;
        }

        if (hit.collider == terrainCollider)
        {
            Vector3 localPoint = transform.InverseTransformPoint(hit.point);
            TerrainSample sample = EvaluateTerrain(localPoint.x, localPoint.z);
            SetStatus(BiomeName(sample.biome) + " · elevação " + sample.height.ToString("0.0"));
        }
    }

    private void OnGUI()
    {
        GUILayout.BeginArea(new Rect(10f, 10f, 278f, 202f), GUI.skin.box);
        GUILayout.Label("MUNDO DE CAMPANHA");
        GUILayout.Label("Seed: " + seed + "   Locais: " + locations.Count);
        if (GUILayout.Button("Gerar novo mundo"))
        {
            seed = CreateRandomSeed();
            GenerateWorld();
        }

        if (selectedLocation != null)
        {
            GUILayout.Space(4f);
            GUILayout.Label(selectedLocation.name + " — " + selectedLocation.type);
            if (partyLocation == selectedLocation)
                GUILayout.Label("Sua companhia está aqui.");
            else
                GUILayout.Label("Clique em outro local para viajar até lá.");
        }
        GUILayout.Space(4f);
        GUILayout.Label("WASD mover · Q/E girar · roda do mouse zoom");
        if (Time.unscaledTime < statusMessageUntil)
            GUILayout.Label(statusMessage);
        GUILayout.EndArea();

        if (mapCamera == null)
            return;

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

    private void OnDestroy()
    {
        DestroyRuntimeObject(terrainMesh);
        DestroyRuntimeObject(featureMesh);
        DestroyRuntimeObject(terrainMaterial);
        DestroyRuntimeObject(featureMaterial);
        DestroyRuntimeObject(roadMaterial);
        DestroyRuntimeObject(riverMaterial);
        DestroyRuntimeObject(locationMaterial);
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
        partyMaterial = new Material(shader) { name = "Campaign World Party" };

        SetMaterialColor(terrainMaterial, Color.white);
        SetMaterialColor(featureMaterial, Color.white);
        SetMaterialColor(roadMaterial, new Color(0.31f, 0.22f, 0.14f));
        SetMaterialColor(riverMaterial, new Color(0.16f, 0.56f, 0.82f));
        SetMaterialColor(locationMaterial, new Color(0.8f, 0.68f, 0.43f));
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

        generatedRoot = new GameObject("Generated Campaign World").transform;
        generatedRoot.SetParent(transform, false);

        BuildTerrain();
        BuildNaturalFeatures();
        BuildRivers();
        BuildLocations();
        ConnectLocations();
        CreatePartyMarker();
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

        if (temperature < 0.22f && sample.height > 0.8f)
        {
            sample.biome = Biome.Snow;
            sample.color = new Color(0.78f, 0.82f, 0.8f);
        }
        else if (sample.height > 2.0f || mountainFactor > 0.58f)
        {
            sample.biome = Biome.Mountain;
            sample.color = new Color(0.43f, 0.44f, 0.39f);
        }
        else if (moisture > 0.79f && landRelief < 0.48f)
        {
            sample.biome = Biome.Swamp;
            sample.color = new Color(0.35f, 0.43f, 0.3f);
        }
        else if (temperature > 0.48f && moisture < 0.28f)
        {
            sample.biome = Biome.Desert;
            sample.color = new Color(0.73f, 0.6f, 0.38f);
        }
        else if (moisture > 0.53f)
        {
            sample.biome = Biome.Forest;
            sample.color = new Color(0.27f, 0.43f, 0.27f);
        }
        else
        {
            sample.biome = Biome.Plains;
            sample.color = new Color(0.5f, 0.58f, 0.34f);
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

        int forestCandidates = Mathf.RoundToInt(worldWidth * worldDepth * 0.035f);
        for (int i = 0; i < forestCandidates; i++)
        {
            float x = Range(random, -worldWidth * 0.48f, worldWidth * 0.48f);
            float z = Range(random, -worldDepth * 0.48f, worldDepth * 0.48f);
            TerrainSample sample = EvaluateTerrain(x, z);
            if (sample.biome != Biome.Forest)
                continue;

            int treeCount = random.Next(2, 5);
            for (int tree = 0; tree < treeCount; tree++)
            {
                float treeX = x + Range(random, -2.4f, 2.4f);
                float treeZ = z + Range(random, -2.4f, 2.4f);
                TerrainSample ground = EvaluateTerrain(treeX, treeZ);
                if (ground.biome != Biome.Forest)
                    continue;

                float scale = Range(random, 0.65f, 1.35f);
                AppendCylinder(vertices, colors, triangles,
                    new Vector3(treeX, ground.height, treeZ), 0.11f * scale, 0.48f * scale, 5,
                    new Color(0.34f, 0.23f, 0.15f));
                AppendCone(vertices, colors, triangles,
                    new Vector3(treeX, ground.height + 0.35f * scale, treeZ), 0.52f * scale, 1.15f * scale, 6,
                    new Color(0.18f, 0.34f, 0.2f));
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

        partyLocation = locations[0];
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

    private void SelectLocation(WorldLocation location)
    {
        selectedLocation = location;
        if (partyLocation == location)
        {
            SetStatus("Sua companhia está em " + location.name + ".");
            return;
        }

        List<RoadConnection> route = FindLocationRoute(partyLocation, location);
        if (route == null || route.Count == 0)
        {
            SetStatus("Não há rota disponível para esse local.");
            return;
        }

        if (partyMovement != null)
            StopCoroutine(partyMovement);
        partyMovement = StartCoroutine(MoveParty(route, location));
        SetStatus("Viajando para " + location.name + "...");
    }

    private List<RoadConnection> FindLocationRoute(WorldLocation start, WorldLocation destination)
    {
        Dictionary<WorldLocation, RoadConnection> cameFrom = new Dictionary<WorldLocation, RoadConnection>();
        HashSet<WorldLocation> visited = new HashSet<WorldLocation> { start };
        Queue<WorldLocation> queue = new Queue<WorldLocation>();
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            WorldLocation current = queue.Dequeue();
            if (current == destination)
                break;

            foreach (RoadConnection connection in roadConnections)
            {
                WorldLocation next = connection.from == current ? connection.to :
                    connection.to == current ? connection.from : null;
                if (next == null || !visited.Add(next))
                    continue;
                cameFrom[next] = connection;
                queue.Enqueue(next);
            }
        }

        if (!visited.Contains(destination))
            return null;

        List<RoadConnection> route = new List<RoadConnection>();
        WorldLocation cursor = destination;
        while (cursor != start)
        {
            if (!cameFrom.TryGetValue(cursor, out RoadConnection connection))
                return null;
            route.Add(connection);
            cursor = connection.from == cursor ? connection.to : connection.from;
        }
        route.Reverse();
        return route;
    }

    private IEnumerator MoveParty(List<RoadConnection> route, WorldLocation destination)
    {
        WorldLocation current = partyLocation;
        foreach (RoadConnection connection in route)
        {
            bool forward = connection.from == current;
            if (forward)
            {
                for (int i = 1; i < connection.points.Count; i++)
                    yield return AnimatePartySegment(connection.points[i - 1], connection.points[i]);
                current = connection.to;
            }
            else
            {
                for (int i = connection.points.Count - 1; i > 0; i--)
                    yield return AnimatePartySegment(connection.points[i], connection.points[i - 1]);
                current = connection.from;
            }
        }

        partyLocation = destination;
        partyMovement = null;
        SetStatus("Sua companhia chegou a " + destination.name + ".");
    }

    private IEnumerator AnimatePartySegment(Vector2 from, Vector2 to)
    {
        Vector3 start = ToWorldPoint(from, 0.7f);
        Vector3 end = ToWorldPoint(to, 0.7f);
        float duration = Mathf.Clamp(Vector2.Distance(from, to) * 0.025f, 0.2f, 1.2f);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            partyMarker.transform.position = Vector3.Lerp(start, end, elapsed / duration);
            yield return null;
        }
        partyMarker.transform.position = end;
    }

    private void UpdatePartyPosition(Vector2 position)
    {
        if (partyMarker != null)
            partyMarker.transform.position = ToWorldPoint(position, 0.7f);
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

        cameraPivot = transform.TransformPoint(Vector3.zero);
        cameraZoom = Mathf.Clamp(Mathf.Max(worldDepth * 0.68f, worldWidth * 0.34f), 18f, 120f);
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
                cameraZoom = Mathf.Clamp(cameraZoom - scroll * 0.025f, 8f, 120f);

            if (mouse.rightButton.isPressed && mouse.delta.ReadValue().sqrMagnitude > 0f)
                cameraYaw += mouse.delta.ReadValue().x * 0.15f;
        }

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
        if (partyMovement != null)
        {
            StopCoroutine(partyMovement);
            partyMovement = null;
        }

        if (generatedRoot != null)
            DestroyRuntimeObject(generatedRoot.gameObject);
        generatedRoot = null;
        terrainCollider = null;
        partyMarker = null;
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

    private static string BiomeName(Biome biome)
    {
        switch (biome)
        {
            case Biome.Ocean: return "Oceano";
            case Biome.Coast: return "Costa";
            case Biome.Forest: return "Floresta";
            case Biome.Desert: return "Deserto";
            case Biome.Mountain: return "Montanhas";
            case Biome.Snow: return "Neve";
            case Biome.Swamp: return "Pântano";
            default: return "Planícies";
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
        return mousePosition.x <= 290f && guiY <= 215f;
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
