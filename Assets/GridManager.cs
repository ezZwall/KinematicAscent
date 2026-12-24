using UnityEngine;

public class GridManager : MonoBehaviour {
    public const int EMPTY = 0;
    public const int PLATFORM = 1;
    public const int SPIKE = 2;
    public const int START = 3;
    public const int GOAL = 4;

    [Header("Grid Dimensions")]
    public int gridWidth = 12;
    public int gridHeight = 20;
    [SerializeField] private float cellSize = 1.0f;
    [SerializeField] private Vector2 gridOriginOffset = Vector2.zero;

    [Header("Cursor & Tile Visuals")]
    public Vector2Int cursorPosition = new Vector2Int(3, 1);
    [SerializeField] private GameObject platformPrefab;
    [SerializeField] private GameObject spikePrefab;
    [SerializeField] private GameObject startPrefab;
    [SerializeField] private GameObject goalPrefab;
    [SerializeField] private GameObject cursorPrefab;

    private int[,] gridMatrix;
    private GameObject[,] tileObjects;
    private GameObject cursorInstance;

    private void Awake() {
        InitializeGrid();
    }

    public void InitializeGrid() {
        if (gridWidth <= 0) {
            gridWidth = 12;
        }
        if (gridHeight <= 0) {
            gridHeight = 20;
        }

        ClearSpawnedObjects();

        gridMatrix = new int[gridWidth, gridHeight];
        tileObjects = new GameObject[gridWidth, gridHeight];

        cursorPosition = new Vector2Int(
            Mathf.Clamp(cursorPosition.x, 0, gridWidth - 1),
            Mathf.Clamp(cursorPosition.y, 0, gridHeight - 1)
        );
        UpdateCursorVisual();
    }

    public int[,] GetGridMatrix() {
        if (gridMatrix == null) {
            InitializeGrid();
        }
        return gridMatrix;
    }

    public Vector3 CellToWorld(int x, int y) {
        Vector3 localPos = new Vector3(
            gridOriginOffset.x + (x + 0.5f) * cellSize,
            gridOriginOffset.y + (y + 0.5f) * cellSize,
            0f
        );
        return transform.TransformPoint(localPos);
    }

    public void SetTile(int x, int y, int tileType) {
        if (gridMatrix == null) {
            InitializeGrid();
        }
        if (x < 0 || x >= gridWidth || y < 0 || y >= gridHeight) {
            return;
        }

        if (tileType == GOAL || tileType == START) {
            ClearTileType(tileType);
        }

        gridMatrix[x, y] = tileType;
        RebuildTileVisual(x, y, tileType);
    }

    public void MoveCursor(Vector2Int delta) {
        if (gridMatrix == null) {
            InitializeGrid();
        }

        cursorPosition = new Vector2Int(
            Mathf.Clamp(cursorPosition.x + delta.x, 0, gridWidth - 1),
            Mathf.Clamp(cursorPosition.y + delta.y, 0, gridHeight - 1)
        );
        UpdateCursorVisual();
    }

    public void ToggleTileAtCursor(int tileType) {
        if (gridMatrix == null) {
            InitializeGrid();
        }

        int x = cursorPosition.x;
        int y = cursorPosition.y;
        int current = gridMatrix[x, y];

        if (current == START || current == GOAL) {
            return;
        }

        int nextType = (current == tileType) ? EMPTY : tileType;
        SetTile(x, y, nextType);

        if (nextType == PLATFORM) {
            Vector2Int goalCoord = FindTileCoord(GOAL);
            float topY = (y + 1) * cellSize;
            //Debug.Log($"Platform placed | goal place: {goalCoord} | current place: ({x}, {y}) | top y: {topY}");
        }
    }

    private Vector2Int FindTileCoord(int tileType) {
        for (int gx = 0; gx < gridWidth; gx++) {
            for (int gy = 0; gy < gridHeight; gy++) {
                if (gridMatrix[gx, gy] == tileType) {
                    return new Vector2Int(gx, gy);
                }
            }
        }
        return new Vector2Int(-1, -1);
    }

    private void ClearTileType(int tileType) {
        for (int gx = 0; gx < gridWidth; gx++) {
            for (int gy = 0; gy < gridHeight; gy++) {
                if (gridMatrix[gx, gy] == tileType) {
                    gridMatrix[gx, gy] = EMPTY;
                    RebuildTileVisual(gx, gy, EMPTY);
                }
            }
        }
    }

    private void RebuildTileVisual(int x, int y, int tileType) {
        if (tileObjects[x, y] != null) {
            Destroy(tileObjects[x, y]);
            tileObjects[x, y] = null;
        }

        GameObject prefab = GetPrefab(tileType);
        if (prefab != null) {
            tileObjects[x, y] = Instantiate(prefab, CellToWorld(x, y), Quaternion.identity, transform);
        }
    }

    private GameObject GetPrefab(int tileType) {
        switch (tileType) {
            case PLATFORM: return platformPrefab;
            case SPIKE: return spikePrefab;
            case START: return startPrefab;
            case GOAL: return goalPrefab;
            default: return null;
        }
    }

    private void UpdateCursorVisual() {
        if (cursorPrefab == null) {
            return;
        }
        if (cursorInstance == null) {
            cursorInstance = Instantiate(cursorPrefab, transform);
        }
        cursorInstance.transform.position = CellToWorld(cursorPosition.x, cursorPosition.y);
    }

    private void ClearSpawnedObjects() {
        if (tileObjects != null) {
            for (int x = 0; x < tileObjects.GetLength(0); x++) {
                for (int y = 0; y < tileObjects.GetLength(1); y++) {
                    if (tileObjects[x, y] != null) {
                        Destroy(tileObjects[x, y]);
                        tileObjects[x, y] = null;
                    }
                }
            }
        }
        if (cursorInstance != null) {
            Destroy(cursorInstance);
            cursorInstance = null;
        }
    }
}