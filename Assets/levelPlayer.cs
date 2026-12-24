using System.IO;
using UnityEngine;

/// <summary>
/// Level Loader for Play-Testing PCGRL Generated Text Levels.
/// Loads saved grid text files from Assets/Logs/GeneratedLevels/ and populates
/// the GridManager, spawning a playable avatar at the START tile.
/// </summary>
public class LevelLoader : MonoBehaviour {
    [Header("References")]
    [SerializeField] private GridManager gridManager;
    [SerializeField] private GameObject playerPrefab;
    [SerializeField] private float cellSize = 1.0f;

    [Header("Level to Load")]
    [Tooltip("Relative file path under Assets/, e.g., Logs/GeneratedLevels/<folder>/level_0001.txt")]
    [SerializeField] private string relativeFilePath = "Logs/GeneratedLevels/latest/level_0001.txt";

    private GameObject currentSpawnedPlayer;

    private void Start() {
        EnsureGridManager();
    }

    private void EnsureGridManager() {
        if (gridManager != null) return;
        gridManager = GetComponentInParent<GridManager>();
        if (gridManager == null) {
#if UNITY_2023_1_OR_NEWER
            gridManager = FindAnyObjectByType<GridManager>();
#else
            gridManager = FindObjectOfType<GridManager>();
#endif
        }
    }

    [ContextMenu("Load Level & Spawn Player")]
    public void LoadAndPlayTest() {
        EnsureGridManager();

        if (gridManager == null) {
            Debug.LogError("[LevelLoader] GridManager reference missing!");
            return;
        }

        string fullPath = Path.Combine(Application.dataPath, relativeFilePath);
        if (!File.Exists(fullPath)) {
            Debug.LogError($"[LevelLoader] Could not find level file at: {fullPath}");
            return;
        }

        string[] lines = File.ReadAllLines(fullPath);
        if (lines.Length == 0) return;

        int height = lines.Length;
        int width = 0;

        foreach (var line in lines) {
            string trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            int lineLen = 0;
            if (trimmed.Contains(",") || trimmed.Contains(" ")) {
                lineLen = trimmed.Split(new char[] { ',', ' ' }, System.StringSplitOptions.RemoveEmptyEntries).Length;
            }
            else {
                lineLen = trimmed.Length;
            }
            if (lineLen > width) width = lineLen;
        }

        if (width == 0) return;

        int[,] gridMatrix = new int[width, height];
        Vector2Int startTilePos = Vector2Int.zero;
        bool foundStart = false;

        for (int y = 0; y < height; y++) {
            int gridY = height - 1 - y;
            string trimmed = lines[y].Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            if (trimmed.Contains(",") || trimmed.Contains(" ")) {
                string[] tokens = trimmed.Split(new char[] { ',', ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
                for (int x = 0; x < Mathf.Min(width, tokens.Length); x++) {
                    if (int.TryParse(tokens[x], out int tileType)) {
                        gridMatrix[x, gridY] = tileType;
                        if (tileType == GridManager.START) {
                            startTilePos = new Vector2Int(x, gridY);
                            foundStart = true;
                        }
                    }
                }
            }
            else {
                for (int x = 0; x < Mathf.Min(width, trimmed.Length); x++) {
                    char c = trimmed[x];
                    int tileType = GridManager.EMPTY;
                    if (c == '#') tileType = GridManager.PLATFORM;
                    else if (c == '^') tileType = GridManager.SPIKE;
                    else if (c == 'S') tileType = GridManager.START;
                    else if (c == 'G') tileType = GridManager.GOAL;

                    gridMatrix[x, gridY] = tileType;
                    if (tileType == GridManager.START) {
                        startTilePos = new Vector2Int(x, gridY);
                        foundStart = true;
                    }
                }
            }
        }

        gridManager.InitializeGrid();
        for (int x = 0; x < width; x++) {
            for (int y = 0; y < height; y++) {
                gridManager.SetTile(x, y, gridMatrix[x, y]);
            }
        }

        if (foundStart) {
            Vector3 spawnWorldPos = gridManager.transform.TransformPoint(new Vector3(startTilePos.x * cellSize + 0.5f, startTilePos.y * cellSize + 1.0f, 0f));

            if (currentSpawnedPlayer != null) {
                Destroy(currentSpawnedPlayer);
            }

            if (playerPrefab != null) {
                currentSpawnedPlayer = Instantiate(playerPrefab, spawnWorldPos, Quaternion.identity);

                PlayerController pc = currentSpawnedPlayer.GetComponent<PlayerController>();
                if (pc != null) {
                    Transform gc = currentSpawnedPlayer.transform.Find("GroundCheck");
                    if (gc == null) {
                        GameObject gcObj = new GameObject("GroundCheck");
                        gcObj.transform.SetParent(currentSpawnedPlayer.transform);
                        gcObj.transform.localPosition = new Vector3(0f, -0.05f, 0f);
                    }
                }

                Debug.Log($"<color=green><b>[LevelLoader] Successfully loaded {relativeFilePath}! Player spawned at START tile ({startTilePos.x}, {startTilePos.y}).</b></color>");
            }
            else {
                Debug.LogWarning($"[LevelLoader] Level loaded from {relativeFilePath}, but no playerPrefab is assigned in Inspector to spawn.");
            }
        }
        else {
            Debug.LogWarning($"[LevelLoader] Level loaded from {relativeFilePath}, but no START tile ('S' or {GridManager.START}) was found in the grid.");
        }
    }
}
