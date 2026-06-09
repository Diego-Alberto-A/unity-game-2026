using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
#if UNITY_EDITOR
using UnityEditor;
#endif

// Builds the little racing game at runtime so the scene stays empty/simple.
public sealed class RacingGameBootstrap : MonoBehaviour
{
    private const float RoadWidth = 18f;
    private const int TotalLaps = 3;
    private const float StartCountdownSeconds = 3f;

    // These points are both the track shape and the checkpoint graph for A*.
    private readonly Vector3[] trackPoints =
    {
        new Vector3(0f, 0f, -78f),
        new Vector3(44f, 0f, -73f),
        new Vector3(78f, 0f, -54f),
        new Vector3(94f, 0f, -18f),
        new Vector3(88f, 0f, 23f),
        new Vector3(63f, 0f, 59f),
        new Vector3(21f, 0f, 78f),
        new Vector3(-24f, 0f, 73f),
        new Vector3(-63f, 0f, 55f),
        new Vector3(-88f, 0f, 18f),
        new Vector3(-94f, 0f, -22f),
        new Vector3(-70f, 0f, -55f),
        new Vector3(-34f, 0f, -75f)
    };

    private Material grassMaterial;
    private Material roadMaterial;
    private Material barrierMaterial;
    private Material checkpointMaterial;
    private Material coneMaterial;
    private Material tireMaterial;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateGameOnPlay()
    {
        if (FindAnyObjectByType<RacingGameBootstrap>() != null || GameObject.Find("RacingGameRoot") != null)
        {
            return;
        }

        new GameObject("RacingGameRoot").AddComponent<RacingGameBootstrap>();
    }

    private void Start()
    {
        DontDestroyOnLoad(gameObject);
        CreateMaterials();
        TrackGraph graph = BuildTrack();
        RaceManager manager = gameObject.AddComponent<RaceManager>();
        manager.Initialize(graph, TotalLaps, StartCountdownSeconds);

        Transform carParent = new GameObject("Cars").transform;
        carParent.SetParent(transform);

        RaceProgress player = CreateCar(
            "Player",
            new Color(0.95f, 0.15f, 0.1f),
            -5.8f,
            0,
            carParent,
            graph,
            manager,
            true);

        CreateCar(
            "Super Smart AI",
            new Color(0.1f, 0.45f, 1f),
            -1.9f,
            0,
            carParent,
            graph,
            manager,
            false,
            new AILevel(10, 27f, 7.25f, 0.035f, 0.65f, 0.025f, 0.15f, 0.15f));

        CreateCar(
            "Normal AI",
            new Color(0.95f, 0.8f, 0.12f),
            1.9f,
            2,
            carParent,
            graph,
            manager,
            false,
            new AILevel(5, 23.5f, 6f, 0.11f, 1.65f, 0.12f, 0.35f, 0.35f));

        CreateCar(
            "Super Dumb AI",
            new Color(0.15f, 0.85f, 0.35f),
            5.8f,
            3,
            carParent,
            graph,
            manager,
            false,
            new AILevel(2, 19f, 4.4f, 0.28f, 4.2f, 0.34f, 0.85f, 0.85f));

        SetupCamera(player.transform);
        SetupMusic();
        gameObject.AddComponent<RaceHud>().Initialize(manager, player);
    }

    // Simple color materials. Some also get a tiny 1px texture so they count as textured.
    private void CreateMaterials()
    {
        grassMaterial = CreateColorMaterial("Grass", new Color(0.18f, 0.5f, 0.19f));
        roadMaterial = CreateColorMaterial("Road", new Color(0.07f, 0.07f, 0.075f));
        barrierMaterial = CreateColorMaterial("Barrier", new Color(0.93f, 0.93f, 0.88f));
        checkpointMaterial = CreateColorMaterial("Checkpoint Yellow", new Color(1f, 0.73f, 0.08f));
        coneMaterial = CreateColorMaterial("Cone Orange", new Color(1f, 0.32f, 0.04f));
        tireMaterial = CreateColorMaterial("Tire", new Color(0.02f, 0.02f, 0.025f));
    }

    // Makes the whole track out of basic Unity cubes and checkpoint objects.
    private TrackGraph BuildTrack()
    {
        Transform worldParent = new GameObject("Generated Track").transform;
        worldParent.SetParent(transform);

        GameObject grass = GameObject.CreatePrimitive(PrimitiveType.Cube);
        grass.name = "Grass Field";
        grass.transform.SetParent(worldParent);
        grass.transform.position = new Vector3(0f, -0.08f, 0f);
        grass.transform.localScale = new Vector3(230f, 0.12f, 205f);
        AssignMaterial(grass, grassMaterial);

        for (int i = 0; i < trackPoints.Length; i++)
        {
            Vector3 start = trackPoints[i];
            Vector3 end = trackPoints[(i + 1) % trackPoints.Length];
            BuildRoadSegment(worldParent, start, end, i);
            BuildSegmentBarriers(worldParent, start, end, i);
        }

        TrackGraph graph = gameObject.AddComponent<TrackGraph>();
        var nodes = new List<CheckpointNode>();

        Transform checkpointParent = new GameObject("Checkpoints And A* Nodes").transform;
        checkpointParent.SetParent(worldParent);

        for (int i = 0; i < trackPoints.Length; i++)
        {
            CheckpointNode node = CreateCheckpoint(checkpointParent, i);
            nodes.Add(node);
        }

        for (int i = 0; i < nodes.Count; i++)
        {
            nodes[i].Neighbors.Clear();
            nodes[i].Neighbors.Add(nodes[(i + 1) % nodes.Count]);
        }

        graph.Initialize(nodes);
        return graph;
    }

    // Each road piece is just a stretched cube between two checkpoint points.
    private void BuildRoadSegment(Transform parent, Vector3 start, Vector3 end, int index)
    {
        Vector3 delta = end - start;
        GameObject road = GameObject.CreatePrimitive(PrimitiveType.Cube);
        road.name = $"Road {index:00}";
        road.transform.SetParent(parent);
        road.transform.position = (start + end) * 0.5f;
        road.transform.rotation = Quaternion.LookRotation(delta.normalized, Vector3.up);
        road.transform.localScale = new Vector3(RoadWidth, 0.16f, delta.magnitude + 2.2f);
        AssignMaterial(road, roadMaterial);
    }

    // Cheap guard rails so the track has obvious edges.
    private void BuildSegmentBarriers(Transform parent, Vector3 start, Vector3 end, int index)
    {
        Vector3 delta = end - start;
        Vector3 forward = delta.normalized;
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

        for (int side = -1; side <= 1; side += 2)
        {
            GameObject barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
            barrier.name = $"Barrier {index:00} {(side < 0 ? "Left" : "Right")}";
            barrier.transform.SetParent(parent);
            barrier.transform.position = (start + end) * 0.5f + right * side * (RoadWidth * 0.5f + 0.42f) + Vector3.up * 0.45f;
            barrier.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
            barrier.transform.localScale = new Vector3(0.6f, 0.9f, delta.magnitude + 1.5f);
            AssignMaterial(barrier, barrierMaterial);
        }
    }

    // Checkpoints are triggers for laps and nodes for AI pathfinding.
    private CheckpointNode CreateCheckpoint(Transform parent, int index)
    {
        Vector3 point = trackPoints[index];
        Vector3 previous = trackPoints[(index - 1 + trackPoints.Length) % trackPoints.Length];
        Vector3 next = trackPoints[(index + 1) % trackPoints.Length];
        Vector3 tangent = (next - previous).normalized;
        Quaternion rotation = Quaternion.LookRotation(tangent, Vector3.up);

        GameObject checkpoint = new GameObject(index == 0 ? "Start Finish Checkpoint" : $"Checkpoint {index:00}");
        checkpoint.transform.SetParent(parent);
        checkpoint.transform.position = point + Vector3.up * 0.1f;
        checkpoint.transform.rotation = rotation;

        CheckpointNode node = checkpoint.AddComponent<CheckpointNode>();
        node.Index = index;

        RaceCheckpoint raceCheckpoint = checkpoint.AddComponent<RaceCheckpoint>();
        raceCheckpoint.Index = index;
        raceCheckpoint.Node = node;

        BoxCollider trigger = checkpoint.AddComponent<BoxCollider>();
        trigger.isTrigger = true;
        trigger.center = new Vector3(0f, 1.5f, 0f);
        trigger.size = new Vector3(RoadWidth + 2f, 3.8f, 1.5f);

        GameObject archPrefab = Resources.Load<GameObject>("Models/CheckpointArch");
        GameObject arch = archPrefab != null ? Instantiate(archPrefab, checkpoint.transform) : GameObject.CreatePrimitive(PrimitiveType.Cube);
        arch.name = "Visible Arch";
        arch.transform.SetParent(checkpoint.transform, false);
        arch.transform.localPosition = Vector3.zero;
        arch.transform.localRotation = Quaternion.identity;
        arch.transform.localScale = new Vector3(RoadWidth / 13f, 1f, 1f);
        AssignMaterial(arch, index == 0 ? checkpointMaterial : barrierMaterial);

        CreateConePair(checkpoint.transform);
        return node;
    }

    private void CreateConePair(Transform checkpoint)
    {
        GameObject conePrefab = Resources.Load<GameObject>("Models/MarkerCone");
        for (int side = -1; side <= 1; side += 2)
        {
            GameObject cone = conePrefab != null ? Instantiate(conePrefab, checkpoint) : GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cone.name = side < 0 ? "Left Cone" : "Right Cone";
            cone.transform.localPosition = new Vector3(side * (RoadWidth * 0.5f - 0.8f), 0.02f, -1.1f);
            cone.transform.localRotation = Quaternion.identity;
            cone.transform.localScale = Vector3.one;
            AssignMaterial(cone, coneMaterial);
        }
    }

    // One helper for both player and AI cars so the start grid stays consistent.
    private RaceProgress CreateCar(
        string racerName,
        Color bodyColor,
        float laneOffset,
        int row,
        Transform parent,
        TrackGraph graph,
        RaceManager manager,
        bool isPlayer,
        AILevel aiLevel = null)
    {
        Vector3 start = graph.Nodes[0].transform.position;
        Vector3 forward = graph.DirectionFrom(0);
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        Vector3 spawn = start + forward * (8f + row * 5.1f) + right * laneOffset + Vector3.up * 0.65f;

        GameObject car = new GameObject(racerName);
        car.transform.SetParent(parent);
        car.transform.SetPositionAndRotation(spawn, Quaternion.LookRotation(forward, Vector3.up));

        GameObject carPrefab = Resources.Load<GameObject>("Models/LowPolyCar");
        GameObject visual = carPrefab != null ? Instantiate(carPrefab, car.transform) : GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.name = "Visual";
        visual.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        visual.transform.localScale = Vector3.one;
        PaintCar(visual, bodyColor);

        BoxCollider bodyCollider = car.AddComponent<BoxCollider>();
        bodyCollider.center = new Vector3(0f, 0.48f, 0f);
        bodyCollider.size = new Vector3(2.2f, 1.1f, 4.1f);

        Rigidbody rigidbody = car.AddComponent<Rigidbody>();
        rigidbody.mass = 900f;
        rigidbody.linearDamping = 0.5f;
        rigidbody.angularDamping = 3f;
        rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        rigidbody.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;

        SimpleCarController vehicle = car.AddComponent<SimpleCarController>();
        vehicle.Graph = graph;
        vehicle.Race = manager;
        vehicle.MaxForwardSpeed = isPlayer ? 25f : aiLevel.MaxSpeed;

        RaceProgress progress = car.AddComponent<RaceProgress>();
        progress.RacerName = racerName;
        progress.IsPlayer = isPlayer;
        progress.Initialize(manager, 0);

        if (isPlayer)
        {
            car.AddComponent<PlayerCarInput>().Vehicle = vehicle;
        }
        else
        {
            AICarBrain brain = car.AddComponent<AICarBrain>();
            brain.Vehicle = vehicle;
            brain.Graph = graph;
            brain.Progress = progress;
            brain.NodeDepth = aiLevel.NodeDepth;
            brain.WaypointRadius = aiLevel.WaypointRadius;
            brain.SteeringNoise = aiLevel.SteeringNoise;
            brain.TargetWander = aiLevel.TargetWander;
            brain.MistakeChancePerSecond = aiLevel.MistakeChancePerSecond;
            brain.MistakeSteerStrength = aiLevel.MistakeSteerStrength;
            brain.MistakeThrottleDrop = aiLevel.MistakeThrottleDrop;
        }

        manager.Register(progress);
        return progress;
    }

    // Difficulty is just how far ahead it plans and how much it messes up.
    private sealed class AILevel
    {
        public readonly int NodeDepth;
        public readonly float MaxSpeed;
        public readonly float WaypointRadius;
        public readonly float SteeringNoise;
        public readonly float TargetWander;
        public readonly float MistakeChancePerSecond;
        public readonly float MistakeSteerStrength;
        public readonly float MistakeThrottleDrop;

        public AILevel(
            int nodeDepth,
            float maxSpeed,
            float waypointRadius,
            float steeringNoise,
            float targetWander,
            float mistakeChancePerSecond,
            float mistakeSteerStrength,
            float mistakeThrottleDrop)
        {
            NodeDepth = nodeDepth;
            MaxSpeed = maxSpeed;
            WaypointRadius = waypointRadius;
            SteeringNoise = steeringNoise;
            TargetWander = targetWander;
            MistakeChancePerSecond = mistakeChancePerSecond;
            MistakeSteerStrength = mistakeSteerStrength;
            MistakeThrottleDrop = mistakeThrottleDrop;
        }
    }

    // Plays the converted song as a looping 2D background track.
    private void SetupMusic()
    {
        AudioClip song = LoadRaceSong();
        if (song != null)
        {
            PlaySong(song);
            return;
        }

        StartCoroutine(LoadRaceSongFromFile());
    }

    private void PlaySong(AudioClip song)
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.clip = song;
        source.loop = true;
        source.playOnAwake = false;
        source.ignoreListenerPause = true;
        source.spatialBlend = 0f;
        source.priority = 32;
        source.volume = 0.75f;
        StartCoroutine(PlayMusicWhenLoaded(source));
    }

    private AudioClip LoadRaceSong()
    {
        AudioClip song = Resources.Load<AudioClip>("Audio/race-song");
        if (song != null)
        {
            return song;
        }

#if UNITY_EDITOR
        return AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/RacingGame/Resources/Audio/race-song.wav");
#else
        return null;
#endif
    }

    private IEnumerator LoadRaceSongFromFile()
    {
        string songPath = Path.Combine(Application.dataPath, "RacingGame", "Resources", "Audio", "race-song.wav");
        if (!File.Exists(songPath))
        {
            Debug.LogWarning($"Race music file was not found on disk: {songPath}");
            yield break;
        }

        string songUri = new Uri(songPath).AbsoluteUri;
        using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(songUri, AudioType.WAV))
        {
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"Race music file could not be loaded: {request.error}");
                yield break;
            }

            AudioClip song = DownloadHandlerAudioClip.GetContent(request);
            if (song == null)
            {
                Debug.LogWarning("Race music file loaded, but Unity did not create an AudioClip from it.");
                yield break;
            }

            song.name = "race-song";
            PlaySong(song);
        }
    }

    private IEnumerator PlayMusicWhenLoaded(AudioSource source)
    {
        AudioClip song = source.clip;
        if (song.loadState == AudioDataLoadState.Unloaded)
        {
            song.LoadAudioData();
        }

        float waitUntil = Time.realtimeSinceStartup + 3f;
        while (song.loadState == AudioDataLoadState.Loading && Time.realtimeSinceStartup < waitUntil)
        {
            yield return null;
        }

        if (song.loadState != AudioDataLoadState.Loaded)
        {
            Debug.LogWarning($"Race music did not load. Unity load state: {song.loadState}");
            yield break;
        }

        source.Play();
    }

    // Plain chase camera. Nothing fancy, just follows the player.
    private void SetupCamera(Transform target)
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            camera = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
        }

        camera.fieldOfView = 67f;
        CameraFollow follow = camera.GetComponent<CameraFollow>();
        if (follow == null)
        {
            follow = camera.gameObject.AddComponent<CameraFollow>();
        }

        follow.Target = target;

        if (FindAnyObjectByType<Light>() == null)
        {
            GameObject lightObject = new GameObject("Sun");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.4f;
            lightObject.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
        }
    }

    private static Material CreateColorMaterial(string name, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        Material material = new Material(shader) { name = name };
        ApplyColor(material, color);
        Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        texture.name = $"{name} Color Texture";
        texture.SetPixel(0, 0, color);
        texture.Apply();

        if (material.HasProperty("_BaseMap"))
        {
            material.SetTexture("_BaseMap", texture);
        }
        else if (material.HasProperty("_MainTex"))
        {
            material.SetTexture("_MainTex", texture);
        }

        return material;
    }

    private static void ApplyColor(Material material, Color color)
    {
        if (material.HasProperty("_BaseColor"))
        {
            material.SetColor("_BaseColor", color);
        }

        if (material.HasProperty("_Color"))
        {
            material.SetColor("_Color", color);
        }
    }

    private static void AssignMaterial(GameObject root, Material material)
    {
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
        {
            renderer.sharedMaterial = material;
        }
    }

    private void PaintCar(GameObject visual, Color bodyColor)
    {
        foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>())
        {
            Material[] materials = renderer.sharedMaterials;
            bool changedBody = false;

            for (int i = 0; i < materials.Length; i++)
            {
                Material source = materials[i];
                Material copy = source != null ? new Material(source) : CreateColorMaterial("Car Body", bodyColor);
                string materialName = copy.name.ToLowerInvariant();

                if (materialName.Contains("window"))
                {
                    ApplyColor(copy, new Color(0.42f, 0.78f, 1f));
                }
                else if (materialName.Contains("tire") || materialName.Contains("wheel"))
                {
                    copy = tireMaterial;
                }
                else
                {
                    ApplyColor(copy, bodyColor);
                    changedBody = true;
                }

                materials[i] = copy;
            }

            if (!changedBody && materials.Length == 1)
            {
                materials[0] = CreateColorMaterial("Car Body", bodyColor);
            }

            renderer.sharedMaterials = materials;
        }
    }
}

// Tiny node object used by the A* graph.
public sealed class CheckpointNode : MonoBehaviour
{
    public int Index;
    public readonly List<CheckpointNode> Neighbors = new List<CheckpointNode>();
}

// Trigger data for one checkpoint gate.
public sealed class RaceCheckpoint : MonoBehaviour
{
    public int Index;
    public CheckpointNode Node;
}

// Stores checkpoint order and a few helpers for progress/pathing.
public sealed class TrackGraph : MonoBehaviour
{
    public IReadOnlyList<CheckpointNode> Nodes => nodes;
    public float TotalLength { get; private set; }
    public int LastNodeIndex => nodes.Count == 0 ? 0 : nodes.Count - 1;

    private readonly List<CheckpointNode> nodes = new List<CheckpointNode>();
    private float[] distanceAtNode = Array.Empty<float>();

    public void Initialize(List<CheckpointNode> checkpointNodes)
    {
        nodes.Clear();
        nodes.AddRange(checkpointNodes);
        distanceAtNode = new float[nodes.Count];

        TotalLength = 0f;
        for (int i = 0; i < nodes.Count; i++)
        {
            distanceAtNode[i] = TotalLength;
            TotalLength += Vector3.Distance(NodePosition(i), NodePosition(WrapIndex(i + 1)));
        }
    }

    public int WrapIndex(int index)
    {
        if (nodes.Count == 0)
        {
            return 0;
        }

        int wrapped = index % nodes.Count;
        return wrapped < 0 ? wrapped + nodes.Count : wrapped;
    }

    public Vector3 NodePosition(int index)
    {
        return nodes[WrapIndex(index)].transform.position;
    }

    public Vector3 DirectionFrom(int index)
    {
        Vector3 current = NodePosition(index);
        Vector3 next = NodePosition(index + 1);
        return (next - current).normalized;
    }

    public int FindNearestNodeIndex(Vector3 position)
    {
        float bestDistance = float.PositiveInfinity;
        int bestIndex = 0;

        for (int i = 0; i < nodes.Count; i++)
        {
            float distance = Vector3.SqrMagnitude(nodes[i].transform.position - position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestIndex = i;
            }
        }

        return bestIndex;
    }

    // Used for standings before everyone has finished.
    public float GetTrackProgress(int lastCheckpoint, Vector3 position, int lap)
    {
        if (nodes.Count == 0)
        {
            return 0f;
        }

        int current = lastCheckpoint < 0 ? 0 : WrapIndex(lastCheckpoint);
        int next = WrapIndex(current + 1);
        Vector3 start = NodePosition(current);
        Vector3 end = NodePosition(next);
        Vector3 segment = end - start;
        float segmentLength = segment.magnitude;
        float alongSegment = 0f;

        if (segmentLength > 0.01f)
        {
            alongSegment = Mathf.Clamp(Vector3.Dot(position - start, segment / segmentLength), 0f, segmentLength);
        }

        float baseDistance = lastCheckpoint < 0 ? 0f : distanceAtNode[current];
        return Mathf.Max(0, lap) * TotalLength + baseDistance + alongSegment;
    }
}

// Small A* search over checkpoint nodes. The AI depth decides how far it looks.
public static class AStarPathfinder
{
    public static List<CheckpointNode> FindPath(CheckpointNode start, CheckpointNode goal, int maxSearchDepth)
    {
        var empty = new List<CheckpointNode>();
        if (start == null || goal == null)
        {
            return empty;
        }

        var open = new List<CheckpointNode> { start };
        var cameFrom = new Dictionary<CheckpointNode, CheckpointNode>();
        var depth = new Dictionary<CheckpointNode, int> { [start] = 0 };
        var gScore = new Dictionary<CheckpointNode, float> { [start] = 0f };
        var fScore = new Dictionary<CheckpointNode, float> { [start] = Heuristic(start, goal) };

        while (open.Count > 0)
        {
            CheckpointNode current = open[0];
            float bestScore = GetScore(fScore, current);
            for (int i = 1; i < open.Count; i++)
            {
                float candidateScore = GetScore(fScore, open[i]);
                if (candidateScore < bestScore)
                {
                    current = open[i];
                    bestScore = candidateScore;
                }
            }

            if (current == goal)
            {
                return ReconstructPath(cameFrom, current);
            }

            open.Remove(current);
            int currentDepth = depth[current];
            if (currentDepth >= maxSearchDepth)
            {
                continue;
            }

            foreach (CheckpointNode neighbor in current.Neighbors)
            {
                float tentative = GetScore(gScore, current) + Vector3.Distance(current.transform.position, neighbor.transform.position);
                if (tentative >= GetScore(gScore, neighbor))
                {
                    continue;
                }

                cameFrom[neighbor] = current;
                depth[neighbor] = currentDepth + 1;
                gScore[neighbor] = tentative;
                fScore[neighbor] = tentative + Heuristic(neighbor, goal);

                if (!open.Contains(neighbor))
                {
                    open.Add(neighbor);
                }
            }
        }

        return new List<CheckpointNode> { start, goal };
    }

    private static float Heuristic(CheckpointNode a, CheckpointNode b)
    {
        return Vector3.Distance(a.transform.position, b.transform.position);
    }

    private static float GetScore(Dictionary<CheckpointNode, float> scores, CheckpointNode node)
    {
        return scores.TryGetValue(node, out float score) ? score : float.PositiveInfinity;
    }

    private static List<CheckpointNode> ReconstructPath(Dictionary<CheckpointNode, CheckpointNode> cameFrom, CheckpointNode current)
    {
        var path = new List<CheckpointNode> { current };
        while (cameFrom.TryGetValue(current, out CheckpointNode previous))
        {
            current = previous;
            path.Add(current);
        }

        path.Reverse();
        return path;
    }
}

// Very simple arcade car movement.
public sealed class SimpleCarController : MonoBehaviour
{
    public TrackGraph Graph;
    public RaceManager Race;
    public float MaxForwardSpeed = 24f;
    public float MaxReverseSpeed = 8f;
    public float Acceleration = 18f;
    public float BrakeStrength = 24f;
    public float TurnRate = 115f;
    public float Drag = 7f;
    public float OffRoadSlowdown = 0.6f;
    public float SpeedMultiplier { get; private set; } = 1f;

    private Rigidbody rigidbodyCache;
    private float throttle;
    private float steer;
    private float speed;

    private void Awake()
    {
        rigidbodyCache = GetComponent<Rigidbody>();
    }

    public void SetInput(float throttleInput, float steerInput)
    {
        throttle = Mathf.Clamp(throttleInput, -1f, 1f);
        steer = Mathf.Clamp(steerInput, -1f, 1f);
    }

    // Turbo changes this multiplier, not MaxForwardSpeed, so it doesn't stack.
    public void SetSpeedMultiplier(float multiplier)
    {
        SpeedMultiplier = Mathf.Max(1f, multiplier);
    }

    public void StopCar()
    {
        throttle = 0f;
        steer = 0f;
        speed = 0f;
        SpeedMultiplier = 1f;

        if (rigidbodyCache != null)
        {
            rigidbodyCache.linearVelocity = Vector3.zero;
            rigidbodyCache.angularVelocity = Vector3.zero;
        }
    }

    private void FixedUpdate()
    {
        // Countdown freezes every car here.
        if (Race != null && !Race.CanDrive)
        {
            StopCar();
            return;
        }

        float dt = Time.fixedDeltaTime;
        float accel = throttle >= 0f ? Acceleration : BrakeStrength;
        speed += throttle * accel * dt;

        if (Mathf.Abs(throttle) < 0.05f)
        {
            speed = Mathf.MoveTowards(speed, 0f, Drag * dt);
        }

        speed = Mathf.Clamp(speed, -MaxReverseSpeed, MaxForwardSpeed);
        float effectiveSpeed = speed > 0f ? speed * SpeedMultiplier : speed;

        float turnPower = Mathf.InverseLerp(0.5f, 7f, Mathf.Abs(effectiveSpeed));
        float turn = steer * TurnRate * turnPower * Mathf.Sign(effectiveSpeed == 0f ? 1f : effectiveSpeed) * dt;
        Quaternion nextRotation = rigidbodyCache.rotation * Quaternion.Euler(0f, turn, 0f);
        Vector3 nextPosition = rigidbodyCache.position + nextRotation * Vector3.forward * (effectiveSpeed * dt);

        if (Graph != null && DistanceFromTrack(nextPosition) > 9f)
        {
            speed *= OffRoadSlowdown;
        }

        rigidbodyCache.MoveRotation(nextRotation);
        rigidbodyCache.MovePosition(nextPosition);
    }

    private float DistanceFromTrack(Vector3 position)
    {
        if (Graph.Nodes.Count == 0)
        {
            return 0f;
        }

        float best = float.PositiveInfinity;
        for (int i = 0; i < Graph.Nodes.Count; i++)
        {
            Vector3 a = Graph.NodePosition(i);
            Vector3 b = Graph.NodePosition(i + 1);
            Vector3 projection = ClosestPointOnSegment(a, b, position);
            best = Mathf.Min(best, Vector3.Distance(projection, position));
        }

        return best;
    }

    private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 point)
    {
        Vector3 ab = b - a;
        float denominator = Vector3.Dot(ab, ab);
        if (denominator <= 0.0001f)
        {
            return a;
        }

        float t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / denominator);
        return a + ab * t;
    }
}

// Reads keyboard/gamepad and owns the player's limited turbo.
public sealed class PlayerCarInput : MonoBehaviour
{
    public SimpleCarController Vehicle;
    public float TurboSecondsRemaining { get; private set; } = 10f;
    public bool TurboActive { get; private set; }

    private const float TurboMultiplier = 1.5f;

    public void CancelTurbo()
    {
        TurboActive = false;
        if (Vehicle != null)
        {
            Vehicle.SetSpeedMultiplier(1f);
        }
    }

    private void Update()
    {
        if (Vehicle == null)
        {
            return;
        }

        Keyboard keyboard = Keyboard.current;
        Gamepad gamepad = Gamepad.current;

        float throttle = 0f;
        float steer = 0f;
        bool wantsTurbo = false;

        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed)
            {
                throttle += 1f;
            }

            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed)
            {
                throttle -= 1f;
            }

            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
            {
                steer -= 1f;
            }

            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
            {
                steer += 1f;
            }

            if (keyboard.spaceKey.isPressed)
            {
                throttle = -1f;
            }

            wantsTurbo = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
        }

        if (gamepad != null)
        {
            steer += gamepad.leftStick.x.ReadValue();
            throttle += gamepad.rightTrigger.ReadValue();
            throttle -= gamepad.leftTrigger.ReadValue();
        }

        // Shift can be tapped in chunks. Only the actual held time is spent.
        bool raceAllowsTurbo = Vehicle.Race == null || Vehicle.Race.CanDrive;
        TurboActive = raceAllowsTurbo && wantsTurbo && TurboSecondsRemaining > 0f;

        if (TurboActive)
        {
            TurboSecondsRemaining = Mathf.Max(0f, TurboSecondsRemaining - Time.deltaTime);
            if (TurboSecondsRemaining <= 0f)
            {
                TurboActive = false;
            }
        }

        Vehicle.SetSpeedMultiplier(TurboActive ? TurboMultiplier : 1f);
        Vehicle.SetInput(throttle, steer);
    }
}

// AI brain: plan with A*, add some bad driving, then send steering/throttle.
public sealed class AICarBrain : MonoBehaviour
{
    public SimpleCarController Vehicle;
    public TrackGraph Graph;
    public RaceProgress Progress;
    public int NodeDepth = 3;
    public float WaypointRadius = 5.5f;
    public float SteeringNoise = 0.1f;
    public float TargetWander = 1f;
    public float MistakeChancePerSecond = 0.1f;
    public float MistakeSteerStrength = 0.25f;
    public float MistakeThrottleDrop = 0.25f;

    private readonly List<CheckpointNode> path = new List<CheckpointNode>();
    private int pathCursor;
    private int lastStartIndex = -999;
    private int lastGoalIndex = -999;
    private float noiseSeed;
    private float mistakeTimer;
    private float activeMistakeSteer;
    private float activeMistakeThrottleDrop;

    private void Awake()
    {
        noiseSeed = UnityEngine.Random.Range(0f, 1000f);
    }

    private void FixedUpdate()
    {
        if (Vehicle == null || Graph == null || Graph.Nodes.Count == 0)
        {
            return;
        }

        if (Progress != null && Progress.Finished)
        {
            Vehicle.SetInput(0f, 0f);
            return;
        }

        // Start from the last clean checkpoint, not the exact car position.
        int startIndex = Progress != null && Progress.LastPassedCheckpoint >= 0
            ? Progress.LastPassedCheckpoint
            : Graph.FindNearestNodeIndex(transform.position);

        // Better AI gets a farther goal, dumb AI only looks a little ahead.
        int goalIndex = Graph.WrapIndex(startIndex + Mathf.Max(1, NodeDepth));
        if (path.Count == 0 || startIndex != lastStartIndex || goalIndex != lastGoalIndex)
        {
            Replan(startIndex, goalIndex);
        }

        // The target gets offset a bit so the AI does not drive perfectly.
        CheckpointNode targetNode = path.Count > 0 ? path[Mathf.Clamp(pathCursor, 0, path.Count - 1)] : Graph.Nodes[goalIndex];
        Vector3 target = targetNode.transform.position;
        target += GetNoisyTargetOffset(targetNode.Index);
        Vector3 flatTarget = new Vector3(target.x, transform.position.y, target.z);

        if (Vector3.Distance(transform.position, flatTarget) < WaypointRadius && pathCursor < path.Count - 1)
        {
            pathCursor++;
            targetNode = path[pathCursor];
            target = targetNode.transform.position + GetNoisyTargetOffset(targetNode.Index);
            flatTarget = new Vector3(target.x, transform.position.y, target.z);
        }

        Vector3 localTarget = transform.InverseTransformPoint(flatTarget);
        float angle = Vector3.SignedAngle(transform.forward, (flatTarget - transform.position).normalized, Vector3.up);
        float steer = Mathf.Clamp(angle / 42f, -1f, 1f);
        float throttle = localTarget.z > -1.5f ? 1f : -0.35f;
        steer += GetSteeringNoise();

        if (Mathf.Abs(angle) > 70f)
        {
            throttle *= 0.45f;
        }

        ApplyRandomMistake(ref steer, ref throttle);
        Vehicle.SetInput(Mathf.Clamp(throttle, -1f, 1f), Mathf.Clamp(steer, -1f, 1f));
    }

    // This is where the A* search actually runs.
    private void Replan(int startIndex, int goalIndex)
    {
        path.Clear();
        path.AddRange(AStarPathfinder.FindPath(
            Graph.Nodes[startIndex],
            Graph.Nodes[goalIndex],
            Mathf.Max(NodeDepth + 2, 4)));

        pathCursor = path.Count > 1 ? 1 : 0;
        lastStartIndex = startIndex;
        lastGoalIndex = goalIndex;
    }

    private Vector3 GetNoisyTargetOffset(int targetNodeIndex)
    {
        if (TargetWander <= 0f)
        {
            return Vector3.zero;
        }

        float wave = Mathf.PerlinNoise(noiseSeed, Time.time * 0.45f) * 2f - 1f;
        Vector3 direction = Graph.DirectionFrom(targetNodeIndex);
        Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
        return right * wave * TargetWander;
    }

    private float GetSteeringNoise()
    {
        if (SteeringNoise <= 0f)
        {
            return 0f;
        }

        return (Mathf.PerlinNoise(noiseSeed + 23.7f, Time.time * 1.35f) * 2f - 1f) * SteeringNoise;
    }

    // Bigger values here make the bad AI swerve or lift off more often.
    private void ApplyRandomMistake(ref float steer, ref float throttle)
    {
        float dt = Time.fixedDeltaTime;

        if (mistakeTimer <= 0f && MistakeChancePerSecond > 0f && UnityEngine.Random.value < MistakeChancePerSecond * dt)
        {
            mistakeTimer = UnityEngine.Random.Range(0.25f, 1.1f);
            activeMistakeSteer = UnityEngine.Random.Range(-MistakeSteerStrength, MistakeSteerStrength);
            activeMistakeThrottleDrop = UnityEngine.Random.Range(MistakeThrottleDrop * 0.35f, MistakeThrottleDrop);
        }

        if (mistakeTimer <= 0f)
        {
            return;
        }

        mistakeTimer -= dt;
        steer += activeMistakeSteer;
        throttle -= activeMistakeThrottleDrop;
    }
}

// Per-car lap/checkpoint state.
public sealed class RaceProgress : MonoBehaviour
{
    public string RacerName = "Racer";
    public bool IsPlayer;
    public int CurrentLap { get; private set; }
    public int NextCheckpoint { get; private set; }
    public int LastPassedCheckpoint { get; private set; } = -1;
    public bool Finished { get; private set; }
    public float FinishTime { get; private set; } = -1f;
    public int FinishPosition { get; private set; }

    private RaceManager manager;

    public void Initialize(RaceManager raceManager, int startingCheckpoint = -1)
    {
        manager = raceManager;
        CurrentLap = 0;
        LastPassedCheckpoint = startingCheckpoint;
        NextCheckpoint = startingCheckpoint >= 0 ? manager.Graph.WrapIndex(startingCheckpoint + 1) : 0;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (Finished || manager == null)
        {
            return;
        }

        RaceCheckpoint checkpoint = other.GetComponent<RaceCheckpoint>();
        if (checkpoint == null || checkpoint.Index != NextCheckpoint)
        {
            return;
        }

        int previousCheckpoint = LastPassedCheckpoint;
        // A lap only counts when the car reaches the start after the last node.
        bool completedLap = checkpoint.Index == 0 && previousCheckpoint == manager.Graph.LastNodeIndex;

        LastPassedCheckpoint = checkpoint.Index;
        NextCheckpoint = manager.Graph.WrapIndex(NextCheckpoint + 1);

        if (completedLap)
        {
            CurrentLap++;
            if (CurrentLap >= manager.TotalLaps)
            {
                manager.RecordFinish(this);
            }
        }
    }

    public float ProgressDistance()
    {
        return manager != null ? manager.Graph.GetTrackProgress(LastPassedCheckpoint, transform.position, CurrentLap) : 0f;
    }

    internal void MarkFinished(float finishTime, int finishPosition)
    {
        Finished = true;
        FinishTime = finishTime;
        FinishPosition = finishPosition;

        SimpleCarController vehicle = GetComponent<SimpleCarController>();
        if (vehicle != null)
        {
            vehicle.StopCar();
        }

        PlayerCarInput playerInput = GetComponent<PlayerCarInput>();
        if (playerInput != null)
        {
            playerInput.CancelTurbo();
            playerInput.enabled = false;
        }

        AICarBrain aiBrain = GetComponent<AICarBrain>();
        if (aiBrain != null)
        {
            aiBrain.enabled = false;
        }
    }
}

// Owns countdown, timer, standings, and finish order.
public sealed class RaceManager : MonoBehaviour
{
    public TrackGraph Graph { get; private set; }
    public int TotalLaps { get; private set; }
    public IReadOnlyList<RaceProgress> Racers => racers;
    public bool RaceStarted { get; private set; }
    public bool CanDrive => RaceStarted;
    public float CountdownRemaining => RaceStarted ? 0f : Mathf.Max(0f, countdownEndsAt - Time.time);
    public float RaceTime => RaceStarted ? Time.time - startTime : 0f;

    private readonly List<RaceProgress> racers = new List<RaceProgress>();
    private readonly List<RaceProgress> finishOrder = new List<RaceProgress>();
    private float startTime;
    private float countdownEndsAt;

    public void Initialize(TrackGraph graph, int totalLaps, float countdownSeconds)
    {
        Graph = graph;
        TotalLaps = totalLaps;
        countdownEndsAt = Time.time + Mathf.Max(0f, countdownSeconds);
        RaceStarted = countdownSeconds <= 0f;
        startTime = RaceStarted ? Time.time : countdownEndsAt;
    }

    private void Update()
    {
        // The race clock starts at GO, not when the scene loads.
        if (RaceStarted || Time.time < countdownEndsAt)
        {
            return;
        }

        RaceStarted = true;
        startTime = Time.time;
    }

    public void Register(RaceProgress progress)
    {
        if (!racers.Contains(progress))
        {
            racers.Add(progress);
        }
    }

    public void RecordFinish(RaceProgress progress)
    {
        if (finishOrder.Contains(progress))
        {
            return;
        }

        finishOrder.Add(progress);
        progress.MarkFinished(RaceTime, finishOrder.Count);
    }

    public int PositionOf(RaceProgress progress)
    {
        if (progress.Finished && progress.FinishPosition > 0)
        {
            return progress.FinishPosition;
        }

        return Standings().IndexOf(progress) + 1;
    }

    public List<RaceProgress> Standings()
    {
        return racers
            .OrderBy(r => r.Finished ? 0 : 1)
            .ThenBy(r => r.Finished ? r.FinishPosition : int.MaxValue)
            .ThenByDescending(r => r.ProgressDistance())
            .ToList();
    }
}

// Keeps the camera behind the player.
public sealed class CameraFollow : MonoBehaviour
{
    public Transform Target;
    public Vector3 Offset = new Vector3(0f, 8.5f, -12.5f);
    public float PositionSmooth = 8f;
    public float RotationSmooth = 10f;

    private void LateUpdate()
    {
        if (Target == null)
        {
            return;
        }

        Vector3 desiredPosition = Target.TransformPoint(Offset);
        transform.position = Vector3.Lerp(transform.position, desiredPosition, 1f - Mathf.Exp(-PositionSmooth * Time.deltaTime));

        Quaternion desiredRotation = Quaternion.LookRotation(Target.position + Vector3.up * 1.1f - transform.position, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation, 1f - Mathf.Exp(-RotationSmooth * Time.deltaTime));
    }
}

// Old-school OnGUI HUD. Good enough for this simple prototype.
public sealed class RaceHud : MonoBehaviour
{
    private RaceManager manager;
    private RaceProgress player;
    private PlayerCarInput playerInput;
    private GUIStyle panelStyle;
    private GUIStyle finishPanelStyle;
    private GUIStyle titleStyle;
    private GUIStyle finishTitleStyle;
    private GUIStyle countdownStyle;
    private GUIStyle textStyle;
    private GUIStyle centerTextStyle;

    public void Initialize(RaceManager raceManager, RaceProgress playerProgress)
    {
        manager = raceManager;
        player = playerProgress;
        playerInput = playerProgress.GetComponent<PlayerCarInput>();
    }

    private void OnGUI()
    {
        if (manager == null || player == null)
        {
            return;
        }

        EnsureStyles();
        float shownTime = player.Finished ? player.FinishTime : manager.RaceTime;

        GUILayout.BeginArea(new Rect(16f, 16f, 340f, 330f), panelStyle);
        GUILayout.Label("Simple A* Racing", titleStyle);
        GUILayout.Label($"Time {FormatTime(shownTime)}", textStyle);
        GUILayout.Label($"Lap {Mathf.Min(player.CurrentLap + 1, manager.TotalLaps)} / {manager.TotalLaps}", textStyle);
        GUILayout.Label($"Position {manager.PositionOf(player)} / {manager.Racers.Count}", textStyle);
        GUILayout.Label($"Next checkpoint {player.NextCheckpoint:00}", textStyle);
        if (playerInput != null)
        {
            string turboState = playerInput.TurboActive ? "ON" : "ready";
            GUILayout.Label($"Turbo {playerInput.TurboSecondsRemaining:0.0}s {turboState}", textStyle);
        }

        GUILayout.Space(8f);
        GUILayout.Label("WASD / Arrows: drive", textStyle);
        GUILayout.Label("Space: brake / reverse", textStyle);
        GUILayout.Label("Shift: turbo", textStyle);
        GUILayout.Space(8f);

        foreach (RaceProgress racer in manager.Standings())
        {
            string done = racer.Finished ? " FINISHED" : string.Empty;
            GUILayout.Label($"{racer.RacerName}: lap {Mathf.Min(racer.CurrentLap + 1, manager.TotalLaps)}{done}", textStyle);
        }

        GUILayout.EndArea();

        if (!manager.RaceStarted)
        {
            DrawCountdownScreen();
        }
        else if (player.Finished)
        {
            DrawFinishScreen();
        }
    }

    private void EnsureStyles()
    {
        if (panelStyle != null)
        {
            return;
        }

        panelStyle = new GUIStyle(GUI.skin.box)
        {
            padding = new RectOffset(14, 14, 12, 12),
            normal = { textColor = Color.white }
        };
        titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 20,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white }
        };
        finishTitleStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 30,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white }
        };
        countdownStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 72,
            fontStyle = FontStyle.Bold,
            normal = { textColor = Color.white }
        };
        textStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 15,
            normal = { textColor = Color.white }
        };
        centerTextStyle = new GUIStyle(textStyle)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 18
        };
        finishPanelStyle = new GUIStyle(GUI.skin.box)
        {
            padding = new RectOffset(22, 22, 20, 20),
            normal = { textColor = Color.white }
        };
    }

    private void DrawCountdownScreen()
    {
        // Big center countdown before anyone can move.
        float width = Mathf.Min(360f, Screen.width - 40f);
        float height = 190f;
        Rect rect = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
        int count = Mathf.Max(1, Mathf.CeilToInt(manager.CountdownRemaining));

        GUILayout.BeginArea(rect, finishPanelStyle);
        GUILayout.Label("Race starts in", centerTextStyle);
        GUILayout.Space(8f);
        GUILayout.Label(count.ToString(), countdownStyle);
        GUILayout.EndArea();
    }

    private void DrawFinishScreen()
    {
        // Shows the player's result, plus the race order.
        float width = Mathf.Min(520f, Screen.width - 40f);
        float height = 300f;
        Rect rect = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);

        GUILayout.BeginArea(rect, finishPanelStyle);
        GUILayout.Label("Finished", finishTitleStyle);
        GUILayout.Space(12f);
        GUILayout.Label($"Your time: {FormatTime(player.FinishTime)}", centerTextStyle);
        GUILayout.Label($"Your position: {Ordinal(player.FinishPosition)} / {manager.Racers.Count}", centerTextStyle);
        GUILayout.Space(12f);

        foreach (RaceProgress racer in manager.Standings())
        {
            string time = racer.Finished ? FormatTime(racer.FinishTime) : FormatTime(manager.RaceTime);
            GUILayout.Label($"{Ordinal(manager.PositionOf(racer))}  {racer.RacerName}  {time}", centerTextStyle);
        }

        GUILayout.EndArea();
    }

    private static string FormatTime(float seconds)
    {
        if (seconds < 0f)
        {
            seconds = 0f;
        }

        int minutes = Mathf.FloorToInt(seconds / 60f);
        float remaining = seconds - minutes * 60f;
        return $"{minutes:00}:{remaining:00.000}";
    }

    private static string Ordinal(int value)
    {
        int lastTwo = value % 100;
        if (lastTwo >= 11 && lastTwo <= 13)
        {
            return $"{value}th";
        }

        switch (value % 10)
        {
            case 1:
                return $"{value}st";
            case 2:
                return $"{value}nd";
            case 3:
                return $"{value}rd";
            default:
                return $"{value}th";
        }
    }
}
