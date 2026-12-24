using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Demo Manager for Play-Testing the Top 5 Most Diverse Generated PCGRL Levels.
/// Reads the generated level .txt files from Assets/Levels. In the editor the list is filled from that
/// folder automatically; the files are stored on this component, so they are packed into a standalone
/// build with the scene. Selects the 5 most mutually diverse maps using layout distance and allows
/// interactive play-testing with keyboard controls and goal completion.
/// </summary>
public class DemoManager : MonoBehaviour {
    [Header("References")]
    [SerializeField] private GridManager gridManager;
    [SerializeField] private GameObject playerPrefab;
    [SerializeField] private float cellSize = 1.0f;

    [Header("Level Source")]
    [Tooltip("Level .txt files. Filled automatically from the folder below in the editor, and packed into the build.")]
    [SerializeField] private TextAsset[] levelAssets;
    [Tooltip("Editor only: project folder the levels are read from.")]
    [SerializeField] private string editorLevelFolder = "Assets/Levels";

    [Header("Demo Settings")]
    [SerializeField] private int selectCount = 5;
    [SerializeField] private bool autoAdvanceOnGoal = true;

    // State Tracking
    private List<TextAsset> selectedLevels = new List<TextAsset>();
    private int currentLevelIndex = 0;
    private GameObject currentSpawnedPlayer;
    private Vector2Int currentGoalTilePos = new Vector2Int(-1, -1);
    private bool levelCleared = false;
    private string statusMessage = "";

#if UNITY_EDITOR
    private void OnValidate() { if (!Application.isPlaying) RefreshLevelsFromFolder(); }
    private void Reset() { RefreshLevelsFromFolder(); }

    // Right-click the DemoManager header > "Refresh Levels From Folder" to reload the list.
    [ContextMenu("Refresh Levels From Folder")]
    private void RefreshLevelsFromFolder() {
        if (string.IsNullOrEmpty(editorLevelFolder) || !UnityEditor.AssetDatabase.IsValidFolder(editorLevelFolder)) return;

        var found = new List<TextAsset>();
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:TextAsset", new[] { editorLevelFolder })) {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) continue; // skip candidates.csv etc.
            TextAsset ta = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if (ta != null) found.Add(ta);
        }
        TextAsset[] sortedFound = found.OrderBy(a => a.name).ToArray();

        bool changed = levelAssets == null || levelAssets.Length != sortedFound.Length;
        if (!changed) {
            for (int i = 0; i < sortedFound.Length; i++) {
                if (levelAssets[i] != sortedFound[i]) { changed = true; break; }
            }
        }
        if (changed) {
            levelAssets = sortedFound;
            UnityEditor.EditorUtility.SetDirty(this);
        }
    }
#endif

    private void Start() {
        if (gridManager == null) gridManager = GetComponentInParent<GridManager>();
        if (gridManager == null) gridManager = FindAnyObjectByType<GridManager>();
        if (gridManager == null) {
            Debug.LogError("[DemoManager] No GridManager found in the scene.");
            statusMessage = "Error: no GridManager in scene";
            return;
        }

        InitializeAndSelectDiverseLevels();
        if (selectedLevels.Count > 0) {
            LoadLevel(0);
        }
    }

    private void Update() {
        // Keyboard Shortcuts for Demo Presentation (New Input System)
        if (Keyboard.current != null) {
            if (Keyboard.current.rKey.wasPressedThisFrame) {
                RestartCurrentLevel();
            }
            else if (Keyboard.current.nKey.wasPressedThisFrame) {
                NextLevel();
            }
            else if (Keyboard.current.pKey.wasPressedThisFrame) {
                PreviousLevel();
            }
        }

        // Automatic Goal Detection via Foot Cell Position
        if (autoAdvanceOnGoal && currentSpawnedPlayer != null && !levelCleared && currentGoalTilePos.x >= 0) {
            Vector3 playerWorldPos = currentSpawnedPlayer.transform.position;
            Vector3 localPos = gridManager.transform.InverseTransformPoint(playerWorldPos);

            int px = Mathf.FloorToInt(localPos.x / cellSize);
            int py = Mathf.FloorToInt(localPos.y / cellSize);

            // Inside the goal cell, or standing on top of it (the A* verifier counts standing on top as reaching the goal)
            if (px == currentGoalTilePos.x && (py == currentGoalTilePos.y || py == currentGoalTilePos.y + 1)) {
                OnGoalReached();
            }
        }
    }

    /// <summary>
    /// Takes the level .txt files assigned in levelAssets, parses them,
    /// and selects the top N most mutually diverse levels.
    /// </summary>
    public void InitializeAndSelectDiverseLevels() {
        selectedLevels.Clear();

#if UNITY_EDITOR
        if (levelAssets == null || levelAssets.Length == 0) RefreshLevelsFromFolder();
#endif
        if (levelAssets == null || levelAssets.Length == 0) {
            Debug.LogError($"[DemoManager] No level files assigned. In the editor, right-click DemoManager > Refresh Levels From Folder (folder: {editorLevelFolder}).");
            statusMessage = "No level files assigned";
            return;
        }

        TextAsset[] sorted = levelAssets.Where(a => a != null).OrderBy(a => a.name).ToArray();

        // Parse every file and skip anything that isn't a valid level (it needs a START and a GOAL tile)
        List<LevelData> allLevels = new List<LevelData>();
        foreach (TextAsset asset in sorted) {
            int[,] matrix = ParseLevelMatrix(asset.text);
            if (matrix == null || !HasStartAndGoal(matrix)) {
                Debug.LogWarning($"[DemoManager] Skipping '{asset.name}': not a valid level (needs S and G).");
                continue;
            }
            allLevels.Add(new LevelData { Asset = asset, Matrix = matrix });
        }

        if (allLevels.Count <= selectCount) {
            selectedLevels = allLevels.Select(l => l.Asset).ToList();
        }
        else {
            // Greedy farthest-point selection: each new level is the one whose nearest chosen level is furthest away
            List<LevelData> chosen = new List<LevelData>();
            chosen.Add(allLevels[0]);

            while (chosen.Count < selectCount && chosen.Count < allLevels.Count) {
                LevelData bestCandidate = null;
                float maxMinDist = -1f;

                foreach (var candidate in allLevels) {
                    if (chosen.Contains(candidate)) continue;

                    float minDistToChosen = float.MaxValue;
                    foreach (var sel in chosen) {
                        float d = ComputeTopologicalDistance(candidate.Matrix, sel.Matrix);
                        if (d < minDistToChosen) minDistToChosen = d;
                    }

                    if (minDistToChosen > maxMinDist) {
                        maxMinDist = minDistToChosen;
                        bestCandidate = candidate;
                    }
                }

                if (bestCandidate != null) chosen.Add(bestCandidate);
                else break;
            }

            selectedLevels = chosen.Select(c => c.Asset).ToList();
        }

        Debug.Log($"<color=cyan><b>[DemoManager] Loaded {selectedLevels.Count} Diverse Levels from {allLevels.Count} valid files</b></color>");
    }

    public void LoadLevel(int index) {
        if (selectedLevels.Count == 0 || index < 0 || index >= selectedLevels.Count) return;

        currentLevelIndex = index;
        levelCleared = false;
        TextAsset asset = selectedLevels[currentLevelIndex];

        int[,] gridMatrix = ParseLevelMatrix(asset.text);
        if (gridMatrix == null) {
            Debug.LogError($"[DemoManager] Could not parse level {asset.name}");
            return;
        }

        int width = gridMatrix.GetLength(0);
        int height = gridMatrix.GetLength(1);

        Vector2Int startTilePos = Vector2Int.zero;
        currentGoalTilePos = new Vector2Int(-1, -1);

        for (int x = 0; x < width; x++) {
            for (int y = 0; y < height; y++) {
                if (gridMatrix[x, y] == GridManager.START) startTilePos = new Vector2Int(x, y);
                if (gridMatrix[x, y] == GridManager.GOAL) currentGoalTilePos = new Vector2Int(x, y);
            }
        }

        // Populate GridManager
        gridManager.InitializeGrid();
        for (int x = 0; x < width; x++) {
            for (int y = 0; y < height; y++) {
                gridManager.SetTile(x, y, gridMatrix[x, y]);
            }
        }

        // Spawn or reposition existing Player Avatar
        Vector3 spawnWorldPos = gridManager.transform.TransformPoint(
            new Vector3(startTilePos.x * cellSize + 0.5f, startTilePos.y * cellSize + 1.0f, 0f)
        );

        if (currentSpawnedPlayer == null) {
            PlayerController existingPC = FindAnyObjectByType<PlayerController>();
            if (existingPC != null) currentSpawnedPlayer = existingPC.gameObject;
        }

        if (currentSpawnedPlayer != null) {
            currentSpawnedPlayer.transform.position = spawnWorldPos;
            Rigidbody2D rb = currentSpawnedPlayer.GetComponent<Rigidbody2D>();
            if (rb != null) rb.linearVelocity = Vector2.zero;
        }
        else if (playerPrefab != null) {
            currentSpawnedPlayer = Instantiate(playerPrefab, spawnWorldPos, Quaternion.identity);
        }

        statusMessage = $"Level {currentLevelIndex + 1}/{selectedLevels.Count} ({asset.name})";
        Debug.Log($"<color=green><b>[DemoManager] Loaded {asset.name}!</b></color>");
    }

    private void OnGoalReached() {
        levelCleared = true;
        Debug.Log($"<color=gold><b>[DemoManager] GOAL REACHED! LEVEL {currentLevelIndex + 1} CLEARED!</b></color>");

        if (currentLevelIndex < selectedLevels.Count - 1) {
            Invoke(nameof(NextLevel), 1.2f);
        }
        else {
            statusMessage = $"DEMO COMPLETE! All {selectedLevels.Count} Diverse Levels Cleared!";
        }
    }

    public void NextLevel() { if (selectedLevels.Count > 0) LoadLevel((currentLevelIndex + 1) % selectedLevels.Count); }
    public void PreviousLevel() { if (selectedLevels.Count > 0) LoadLevel((currentLevelIndex - 1 + selectedLevels.Count) % selectedLevels.Count); }
    public void RestartCurrentLevel() => LoadLevel(currentLevelIndex);

    private bool HasStartAndGoal(int[,] m) {
        bool hasStart = false, hasGoal = false;
        for (int x = 0; x < m.GetLength(0); x++)
            for (int y = 0; y < m.GetLength(1); y++) {
                if (m[x, y] == GridManager.START) hasStart = true;
                if (m[x, y] == GridManager.GOAL) hasGoal = true;
            }
        return hasStart && hasGoal;
    }

    private class LevelData { public TextAsset Asset; public int[,] Matrix; }

    private int GetLineWidth(string line) {
        string trimmed = line.Trim();
        if (trimmed.Contains(",") || trimmed.Contains(" ")) {
            return trimmed.Split(new char[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
        }
        return trimmed.Length;
    }

    private int GetTileTypeFromToken(string token) {
        if (string.IsNullOrEmpty(token)) return GridManager.EMPTY;
        return GetTileTypeFromChar(token[0]);
    }

    private int GetTileTypeFromChar(char c) {
        if (c == '#') return GridManager.PLATFORM;
        if (c == '^') return GridManager.SPIKE;
        if (c == 'S') return GridManager.START;
        if (c == 'G') return GridManager.GOAL;
        if (char.IsDigit(c)) return c - '0';
        return GridManager.EMPTY;
    }

    // Level text: top row first. Returns matrix indexed [x, y] with y = 0 at the bottom.
    private int[,] ParseLevelMatrix(string text) {
        try {
            string[] rawLines = text.Split('\n');
            var lines = rawLines.Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
            if (lines.Length == 0) return null;

            int height = lines.Length;
            int width = GetLineWidth(lines[0]);
            int[,] matrix = new int[width, height];

            for (int y = 0; y < height; y++) {
                int gridY = height - 1 - y;
                string line = lines[y].Trim();

                if (line.Contains(",") || line.Contains(" ")) {
                    string[] tokens = line.Split(new char[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int x = 0; x < Mathf.Min(width, tokens.Length); x++) {
                        matrix[x, gridY] = GetTileTypeFromToken(tokens[x]);
                    }
                }
                else {
                    for (int x = 0; x < Mathf.Min(width, line.Length); x++) {
                        matrix[x, gridY] = GetTileTypeFromChar(line[x]);
                    }
                }
            }
            return matrix;
        }
        catch { return null; }
    }

    private float ComputeTopologicalDistance(int[,] a, int[,] b) {
        int w = a.GetLength(0), h = a.GetLength(1);
        if (b.GetLength(0) != w || b.GetLength(1) != h) return 1f;
        int diff = 0;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                if (a[x, y] != b[x, y]) diff++;
        return (float)diff / (w * h);
    }

    private void OnGUI() {
        float panelWidth = Mathf.Clamp(Screen.width * 0.35f, 280f, 400f);
        float panelHeight = Mathf.Clamp(Screen.height * 0.25f, 75f, 100f);

        GUIStyle boxStyle = new GUIStyle(GUI.skin.box);
        boxStyle.normal.background = Texture2D.whiteTexture;

        Color oldBg = GUI.backgroundColor;
        GUI.backgroundColor = new Color(0.05f, 0.05f, 0.1f, 0.85f);

        GUILayout.BeginArea(new Rect(15, 15, panelWidth, panelHeight), boxStyle);
        GUI.backgroundColor = oldBg;

        GUIStyle headerStyle = new GUIStyle(GUI.skin.label);
        headerStyle.fontSize = Mathf.Clamp(Screen.height / 50, 12, 16);
        headerStyle.fontStyle = FontStyle.Bold;
        headerStyle.normal.textColor = new Color(1.0f, 0.85f, 0.2f);

        GUIStyle bodyStyle = new GUIStyle(GUI.skin.label);
        bodyStyle.fontSize = Mathf.Clamp(Screen.height / 60, 10, 14);
        bodyStyle.wordWrap = true;
        bodyStyle.normal.textColor = Color.white;

        GUILayout.Label("[KINEMATIC ASCENT DEMO]", headerStyle);
        GUILayout.Label(statusMessage, bodyStyle);
        GUILayout.Label("Controls: [N] Next Map | [P] Prev Map", bodyStyle);
        GUILayout.Label("Controls: [R] Restart", bodyStyle);

        GUILayout.EndArea();
    }
}
