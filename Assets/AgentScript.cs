using System.Collections.Generic;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Sensors;
using Unity.MLAgents.Actuators;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class AgentScript : Agent {
    [Header("Curriculum Scaffolding Settings")]
    public int currentStage = 1; // 1 = Air-Drop (Heavy), 2 = Mid-Phase (Partial), 3 = Empty Canvas
    [SerializeField] private int windowSize = 100;

    // Rolling Solvability Window (S_win)
    private Queue<float> solvabilityWindow = new Queue<float>();
    public float currentRollingSuccessRate { get; private set; } = 0f;

    // Exploration Frontier Memory (F_t) - Monotonic Max Reachability
    public float explorationFrontierY { get; private set; } = 0f;

    // References & State Tracking
    [SerializeField] private GridManager gridManager;
    [SerializeField] private Astar astarVerifier;
    [SerializeField] private MetricsLogger metricsLogger;

    private Vector2Int startTile = new Vector2Int(3, 1);
    private Vector2Int goalTile = new Vector2Int(3, 19);
    private Vector2Int lastAppliedStart = new Vector2Int(-1, -1);
    private Vector2Int lastAppliedGoal = new Vector2Int(-1, -1);

    private bool[,] currentEnvelope;
    private bool[] heightBandReached;
    [SerializeField] private int numHeightBands = 5;
    [SerializeField] private float flipRewardBonus = 1.0f;

    [Header("Debug")]
    //[SerializeField] private bool debugAStar = true; // Prints the A* result after every action

    // Heuristic input latch (captured every frame in Update, consumed on decision steps)
    private int pendingMove = 0;   // 1=Up 2=Down 3=Left 4=Right
    private int pendingToggle = 0; // 1=Platform 2=Spike

    // Last A* result, used for logging path length at episode end
    private Astar.SearchResult lastResult;
    private bool warnedNoLogger = false;
    private bool warnedMissingRefs = false;

    [Header("Episode Length")]
    [Tooltip("Used when the Agent's Max Step is 0 (unlimited). Without a limit, episodes would end every step.")]
    [SerializeField] private int fallbackMaxSteps = 1000;
    [Header("Scaffold Layout")]
    [Tooltip("Rows between scaffold platforms (1 = every row, 2 = every other row).")]
    [SerializeField] private int scaffoldRowStep = 1;
    [Tooltip("Sideways offset of every other scaffold platform from the start column.")]
    [SerializeField] private int scaffoldXOffset = 2;
    private int EffectiveMaxStep { get { return MaxStep > 0 ? MaxStep : fallbackMaxSteps; } }

    [Header("Reward Shaping")]
    [SerializeField] private float clutterWeight = 0.1f;
    [Tooltip("ON: floating-clutter penalty only applies once the level is solvable (final cleanliness check).")]
    [SerializeField] private bool clutterOnlyWhenSolvable = false;

    [Header("Synthesis (Rejection Filter)")]
    [Tooltip("ON for synthesis/inference runs (stage 3), OFF while training.")]
    [SerializeField] private bool useRejectionFilter = false;
    [SerializeField] private LevelRejectionFilter rejectionFilter;

    // ========================================================================
    // 1. INITIALIZATION & EPISODE LIFECYCLE
    // ========================================================================
    public override void Initialize() {
        if (MaxStep <= 0) {
            Debug.LogWarning($"[AgentScript] Agent Max Step is {MaxStep}. Using fallbackMaxSteps = {fallbackMaxSteps} as the episode limit. Set Max Step on the Agent component to control this.");
        }
        if (gridManager == null) {
            gridManager = GetComponentInParent<GridManager>();
        }
        if (astarVerifier == null) {
            astarVerifier = GetComponentInParent<Astar>();
        }
        EnsureLogger();
    }

    // Finds the MetricsLogger on this object, a parent, a child, or anywhere in the scene
    private void EnsureLogger() {
        if (metricsLogger != null) return;

        metricsLogger = GetComponentInParent<MetricsLogger>();
        if (metricsLogger == null) metricsLogger = GetComponentInChildren<MetricsLogger>();
        if (metricsLogger == null) {
#if UNITY_2023_1_OR_NEWER
            metricsLogger = FindAnyObjectByType<MetricsLogger>();
#else
            metricsLogger = FindObjectOfType<MetricsLogger>();
#endif
        }

        if (metricsLogger == null && !warnedNoLogger) {
            warnedNoLogger = true;
            Debug.LogWarning("[AgentScript] No MetricsLogger found in the scene - metrics will NOT be logged. Add the MetricsLogger component to a GameObject.");
        }
    }

    public override void OnEpisodeBegin() {
        if (gridManager == null) {
            gridManager = GetComponentInParent<GridManager>();
        }
        if (gridManager == null) return;

        pendingMove = 0;
        pendingToggle = 0;
        lastResult = null;
        EnsureLogger();

        gridManager.InitializeGrid();

        startTile = new Vector2Int(3, 1);
        goalTile = new Vector2Int(3, gridManager.gridHeight - 2);

        // Apply stage scaffolding pre-placement and cursor positioning
        ApplyStageScaffolding();
        if (currentStage == 1) { // Stage 1: Cursor air-dropped at the mid-canvas gap (e.g. 65% scaffold edge)
            int stage1GapY = Mathf.FloorToInt(gridManager.gridHeight * 0.65f);
            gridManager.cursorPosition = new Vector2Int(startTile.x, stage1GapY);
        }
        else if (currentStage == 2) { // Stage 2: Cursor placed at the LAST platform of the 35% scaffolding
            int stage2EdgeY = Mathf.FloorToInt(gridManager.gridHeight * 0.35f);
            gridManager.cursorPosition = new Vector2Int(startTile.x, stage2EdgeY);
        }
        else if (currentStage == 3) {
            gridManager.cursorPosition = new Vector2Int(UnityEngine.Random.Range(1, gridManager.gridWidth - 1), UnityEngine.Random.Range(1, gridManager.gridHeight - 1));
        }
        SyncTiles(force: true);

        heightBandReached = new bool[numHeightBands];
        currentEnvelope = null;
    }

    // ========================================================================
    // 2. SCAFFOLDING GENERATOR
    // ========================================================================
    private void ApplyStageScaffolding() {
        int w = gridManager.gridWidth;
        int h = gridManager.gridHeight;

        // Clear all non-START/GOAL tiles first
        for (int x = 0; x < w; x++) {
            for (int y = 0; y < h; y++) {
                if ((x == startTile.x && y == startTile.y) || (x == goalTile.x && y == goalTile.y))
                    continue;
                gridManager.SetTile(x, y, GridManager.EMPTY);
            }
        }

        switch (currentStage) {
            case 1: // Stage 1: Air-Drop / Heavy Vertical Scaffolding (~65% height)
                PlaceScaffold(Mathf.FloorToInt(h * 0.65f));
                gridManager.cursorPosition = new Vector2Int(startTile.x, Mathf.FloorToInt(h * 0.6f));
                break;

            case 2: // Stage 2: Mid-Phase / Partial Vertical Scaffolding (~35% height)
                PlaceScaffold(Mathf.FloorToInt(h * 0.35f));
                gridManager.cursorPosition = startTile;
                break;

            case 3: // Stage 3: Empty Canvas (Full Level Generation)
                gridManager.cursorPosition = startTile;
                break;
        }
    }

    // Zig-zag staircase of single platforms. Platforms are solid, so consecutive tiles must be offset
    // sideways (a straight column can't be climbed: the avatar would hit the underside of the next one).
    private void PlaceScaffold(int topRow) {
        int w = gridManager.gridWidth;
        int step = Mathf.Max(1, scaffoldRowStep);
        int i = 0;
        for (int y = startTile.y + 1; y <= topRow; y += step, i++) {
            int x = (i % 2 == 0) ? startTile.x + scaffoldXOffset : startTile.x;
            x = Mathf.Clamp(x, 1, w - 2);
            if ((x == startTile.x && y == startTile.y) || (x == goalTile.x && y == goalTile.y)) continue;
            gridManager.SetTile(x, y, GridManager.PLATFORM);
        }
    }

    private void SyncTiles(bool force = false) {
        if (gridManager == null) return;

        if (force || startTile != lastAppliedStart) {
            gridManager.SetTile(startTile.x, startTile.y, GridManager.START);
            lastAppliedStart = startTile;
        }

        if (force || goalTile != lastAppliedGoal) {
            gridManager.SetTile(goalTile.x, goalTile.y, GridManager.GOAL);
            lastAppliedGoal = goalTile;
        }
    }

    // ========================================================================
    // 3. OBSERVATIONS
    // ========================================================================
    public override void CollectObservations(VectorSensor sensor) {
        if (gridManager == null) return;

        // Normalized Cursor Position
        sensor.AddObservation((float)gridManager.cursorPosition.x / Mathf.Max(1, gridManager.gridWidth - 1));
        sensor.AddObservation((float)gridManager.cursorPosition.y / Mathf.Max(1, gridManager.gridHeight - 1));

        int[,] matrix = gridManager.GetGridMatrix();
        if (matrix == null) return;

        // Tile Type Grid Observation
        for (int x = 0; x < gridManager.gridWidth; x++) {
            for (int y = 0; y < gridManager.gridHeight; y++) {
                sensor.AddObservation(matrix[x, y] / 4.0f);
            }
        }

        // Kinematic Trajectory Footprint (Envelope) Observation
        for (int x = 0; x < gridManager.gridWidth; x++) {
            for (int y = 0; y < gridManager.gridHeight; y++) {
                float occupied = (currentEnvelope != null && currentEnvelope[x, y]) ? 1.0f : 0.0f;
                sensor.AddObservation(occupied);
            }
        }
    }

    // ========================================================================
    // 4. ACTIONS, VERIFICATION, & INTRINSIC REWARDS
    // ========================================================================
    public override void OnActionReceived(ActionBuffers actions) {
        if (gridManager == null) gridManager = GetComponentInParent<GridManager>();
        if (astarVerifier == null) astarVerifier = GetComponentInParent<Astar>();
        if (astarVerifier == null) astarVerifier = GetComponentInChildren<Astar>();
        if (astarVerifier == null && gridManager != null) astarVerifier = gridManager.GetComponentInParent<Astar>();
        if (astarVerifier == null && gridManager != null) astarVerifier = gridManager.GetComponentInChildren<Astar>();

        if (gridManager == null || astarVerifier == null) {
            if (!warnedMissingRefs) {
                warnedMissingRefs = true;
                //Debug.LogError($"[AgentScript] Missing reference (gridManager found={gridManager != null}, astarVerifier found={astarVerifier != null}). " +
                //               "The agent does NOTHING and earns 0 reward until these are assigned.", this);
            }
            return;
        }

        Vector2Int delta = Vector2Int.zero;
        int toggleType = 0; // 0 = None, 1 = Platform, 2 = Spike 
                            // Supports both 1-Branch (Size 7) and 2-Branch (Branch 0: Move, Branch 1: Toggle) setups

        if (actions.DiscreteActions.Length == 1) {
            int act = actions.DiscreteActions[0];
            if (act == 1) delta = Vector2Int.up;
            else if (act == 2) delta = Vector2Int.down;
            else if (act == 3) delta = Vector2Int.left;
            else if (act == 4) delta = Vector2Int.right;
            else if (act == 5) toggleType = 1;
            else if (act == 6) toggleType = 2;
        }
        else if (actions.DiscreteActions.Length >= 2) {
            int moveAction = actions.DiscreteActions[0];
            int toggleAction = actions.DiscreteActions[1];
            if (moveAction == 1) delta = Vector2Int.up;
            else if (moveAction == 2) delta = Vector2Int.down;
            else if (moveAction == 3) delta = Vector2Int.left;
            else if (moveAction == 4) delta = Vector2Int.right;

            if (toggleAction == 1) toggleType = 1;
            else if (toggleAction == 2) toggleType = 2;
        } // Apply movement &amp; movement penalty
        if (delta != Vector2Int.zero) {
            gridManager.MoveCursor(delta);
            AddReward(-0.005f); // Small cost per move step to discourage endless wandering
        } // Handle tile toggles
        if (toggleType == 1) {
            gridManager.ToggleTileAtCursor(GridManager.PLATFORM);
        }
        else if (toggleType == 2) { gridManager.ToggleTileAtCursor(GridManager.SPIKE); }

        // Run Kinematic A* Verification
        // Only re-run the (expensive) A* when a tile was toggled, or on the first step of an episode.
        // Cursor moves and idle steps don't change the grid, so the cached result is still valid.
        //bool searched = false;
        if (lastResult == null || toggleType != 0) {
            lastResult = astarVerifier.RunSearch(startTile, goalTile);
            currentEnvelope = lastResult.trajectoryEnvelope;
            //searched = true;
        }
        Astar.SearchResult result = lastResult;

        //if (debugAStar && searched) {
        //Debug.Log($"[A*] solvable={result.isSolvable} | maxReachedY={result.maxReachedY}/{gridManager.gridHeight - 1} | maxReachedX={result.maxReachedX} | pathNodes={result.pathPositions.Count} | step={StepCount}/{MaxStep} | goal={goalTile}");
        //}

        // Compute Intrinsic Rewards
        float heightReward = EvaluateHeightBandFlips(result.trajectoryEnvelope);
        float clutterPenalty = CalculateClutterPenalty(result.trajectoryEnvelope);
        float tightnessBonus = CalculateSpatialTightness(result.trajectoryEnvelope);

        float clutterTerm = (clutterOnlyWhenSolvable && !result.isSolvable) ? 0f : clutterPenalty * clutterWeight;
        float totalStepReward = heightReward - clutterTerm + (tightnessBonus * 0.05f);
        AddReward(totalStepReward);

        // Terminal Episode Conditions
        if (result.isSolvable) {
            AddReward(10.0f); // Solvable Level Bonus
            TrackEpisodeEnd(true, result.maxReachedY);
            EndEpisode();
        }
        else if (StepCount >= EffectiveMaxStep) {
            TrackEpisodeEnd(false, result.maxReachedY);
            EndEpisode();
        }
    }

    // ------------------------------------------------------------------------
    // Heuristic input: key presses are captured every rendered frame in Update()
    // and held until the next decision step, so no taps are dropped.
    // ------------------------------------------------------------------------
    private void Update() {
        int m = 0;
        int t = 0;

#if ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard != null) {
            if (keyboard.iKey.wasPressedThisFrame) m = 1;       // Up
            else if (keyboard.kKey.wasPressedThisFrame) m = 2;  // Down
            else if (keyboard.jKey.wasPressedThisFrame) m = 3;  // Left
            else if (keyboard.lKey.wasPressedThisFrame) m = 4;  // Right

            if (keyboard.pKey.wasPressedThisFrame) t = 1;       // Platform
            else if (keyboard.oKey.wasPressedThisFrame) t = 2;  // Spike
        }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER || !ENABLE_INPUT_SYSTEM
        if (Input.GetKeyDown(KeyCode.I)) m = 1;       // Up
        else if (Input.GetKeyDown(KeyCode.K)) m = 2;  // Down
        else if (Input.GetKeyDown(KeyCode.J)) m = 3;  // Left
        else if (Input.GetKeyDown(KeyCode.L)) m = 4;  // Right

        if (Input.GetKeyDown(KeyCode.P)) t = 1;       // Platform
        else if (Input.GetKeyDown(KeyCode.O)) t = 2;  // Spike
#endif

        // Latch: never overwrite a pending press with "nothing"
        if (m != 0) pendingMove = m;
        if (t != 0) pendingToggle = t;
    }

    public override void Heuristic(in ActionBuffers actionsOut) {
        ActionSegment<int> discreteActions = actionsOut.DiscreteActions;

        if (discreteActions.Length == 1) {
            discreteActions[0] = 0; // Default Idle

            // One action per decision: moves first, toggles wait their turn
            if (pendingMove != 0) {
                discreteActions[0] = pendingMove;       // 1=Up 2=Down 3=Left 4=Right
                pendingMove = 0;
            }
            else if (pendingToggle != 0) {
                discreteActions[0] = 4 + pendingToggle; // 5=Platform 6=Spike
                pendingToggle = 0;
            }
        }
        else if (discreteActions.Length >= 2) {
            discreteActions[0] = pendingMove;   // Move Action
            discreteActions[1] = pendingToggle; // Toggle Action
            pendingMove = 0;
            pendingToggle = 0;
        }
    }

    // ========================================================================
    // 5. STAGE TRANSITION GATING & FRONTIER MEMORY
    // ========================================================================
    public void TrackEpisodeEnd(bool isSolvable, float episodeMaxReachedY) {
        //Debug.Log($"[AgentScript] Episode ended. solvable={isSolvable}, steps={StepCount}, maxStep={MaxStep}");
        int canvasHeight = Mathf.Max(1, gridManager.gridHeight);

        // Update Exploration Frontier Memory (F_t = max(F_{t-1}, d_t))
        if (episodeMaxReachedY > explorationFrontierY) {
            explorationFrontierY = episodeMaxReachedY;
        }
        float frontierRatio = explorationFrontierY / canvasHeight;

        // Update Rolling Solvability Window (S_win)
        solvabilityWindow.Enqueue(isSolvable ? 1.0f : 0.0f);
        if (solvabilityWindow.Count > windowSize) {
            solvabilityWindow.Dequeue();
        }

        // Compute S_win Average
        float sum = 0f;
        foreach (float val in solvabilityWindow) sum += val;
        currentRollingSuccessRate = sum / solvabilityWindow.Count;

        // Log Episode Metrics
        EnsureLogger();
        if (metricsLogger != null) {
            int platforms = 0, spikes = 0;
            int[,] m = gridManager.GetGridMatrix();
            if (m != null) {
                for (int x = 0; x < gridManager.gridWidth; x++) {
                    for (int y = 0; y < gridManager.gridHeight; y++) {
                        if (m[x, y] == GridManager.PLATFORM) platforms++;
                        else if (m[x, y] == GridManager.SPIKE) spikes++;
                    }
                }
            }
            int pathLen = (lastResult != null) ? lastResult.pathPositions.Count : 0;

            metricsLogger.LogEpisode(
                currentStage,
                isSolvable,
                currentRollingSuccessRate,
                explorationFrontierY,
                GetCumulativeReward(),
                StepCount,
                Mathf.RoundToInt(episodeMaxReachedY),
                pathLen,
                platforms,
                spikes
            );
        }

        // Synthesis phase: hand the finished level to the rejection filter
        if (useRejectionFilter) {
            SubmitToRejectionFilter();
        }

        // Curriculum Advancement Thresholds
        if (solvabilityWindow.Count >= windowSize) {
            if (currentStage == 1 && currentRollingSuccessRate >= 0.80f && frontierRatio >= 0.40f) {
                currentStage = 2;
                solvabilityWindow.Clear();
                Debug.Log("<color=green><b>[CURRICULUM] ADVANCED TO STAGE 2!</b></color>");
            }
            else if (currentStage == 2 && currentRollingSuccessRate >= 0.85f && frontierRatio >= 0.90f) {
                currentStage = 3;
                solvabilityWindow.Clear();
                Debug.Log("<color=purple><b>[CURRICULUM] ADVANCED TO STAGE 3 (FULL GENERATION)!</b></color>");
            }
        }
    }

    private void SubmitToRejectionFilter() {
        if (rejectionFilter == null) {
#if UNITY_2023_1_OR_NEWER
            rejectionFilter = FindAnyObjectByType<LevelRejectionFilter>();
#else
            rejectionFilter = FindObjectOfType<LevelRejectionFilter>();
#endif
        }
        if (rejectionFilter == null || rejectionFilter.IsDone) return;

        int[,] grid = gridManager.GetGridMatrix();
        if (grid == null || lastResult == null) return;

        rejectionFilter.Submit(grid, lastResult, currentStage, GetCumulativeReward(), StepCount);
    }

    // ========================================================================
    // 6. HELPER EVALUATION FUNCTIONS
    // ========================================================================
    private float EvaluateHeightBandFlips(bool[,] trajectoryEnvelope) {
        if (trajectoryEnvelope == null || gridManager == null) return 0f;
        float flipReward = 0f;
        int heightPerBand = Mathf.Max(1, gridManager.gridHeight / numHeightBands);
        for (int band = 0; band < numHeightBands; band++) {
            if (heightBandReached[band]) continue;
            int minY = band * heightPerBand;
            int maxY = (band == numHeightBands - 1) ? gridManager.gridHeight - 1 : (band + 1) * heightPerBand - 1;
            bool bandIsReached = false;
            for (int x = 0; x < gridManager.gridWidth && !bandIsReached; x++) {
                for (int y = minY; y <= maxY; y++) {
                    if (trajectoryEnvelope[x, y]) {
                        bandIsReached = true;
                        break;
                    }
                }
            }
            if (bandIsReached) {
                heightBandReached[band] = true;
                flipReward += flipRewardBonus;
            }
        }
        return flipReward;
    }

    private float CalculateClutterPenalty(bool[,] trajectoryEnvelope) {
        if (gridManager == null) return 0f;
        int width = gridManager.gridWidth;
        int height = gridManager.gridHeight;
        int[,] matrix = gridManager.GetGridMatrix();
        if (matrix == null) return 0f;

        int invalidCount = 0;
        for (int x = 0; x < width; x++) {
            for (int y = 0; y < height; y++) {
                if (matrix[x, y] == GridManager.PLATFORM) {
                    bool supportsTrajectory = (trajectoryEnvelope != null && y < height - 1 && trajectoryEnvelope[x, y + 1]);
                    bool hasTerrainConnection = (y == 0) || (y > 0 && matrix[x, y - 1] == GridManager.PLATFORM) ||
                        (x > 0 && matrix[x - 1, y] == GridManager.PLATFORM) || (x < width - 1 && matrix[x + 1, y] == GridManager.PLATFORM);
                    if (!supportsTrajectory && !hasTerrainConnection) {
                        invalidCount++;
                    }
                }
            }
        }
        return (float)invalidCount / (width * height);
    }

    private float CalculateSpatialTightness(bool[,] trajectoryEnvelope) {
        if (gridManager == null || trajectoryEnvelope == null) return 0f;
        int width = gridManager.gridWidth;
        int height = gridManager.gridHeight;
        int[,] matrix = gridManager.GetGridMatrix();
        if (matrix == null) return 0f;

        int envelopeTileCount = 0;
        int tightOverlapCount = 0;

        for (int x = 0; x < width; x++) {
            for (int y = 0; y < height; y++) {
                if (trajectoryEnvelope[x, y]) {
                    envelopeTileCount++;
                    bool nearTerrain = (y > 0 && matrix[x, y - 1] == GridManager.PLATFORM) ||
                        (y < height - 1 && matrix[x, y + 1] == GridManager.PLATFORM) ||
                        (x > 0 && matrix[x - 1, y] == GridManager.PLATFORM) ||
                        (x < width - 1 && matrix[x + 1, y] == GridManager.PLATFORM);
                    if (nearTerrain) tightOverlapCount++;
                }
            }
        }
        return (envelopeTileCount == 0) ? 0f : (float)tightOverlapCount / envelopeTileCount;
    }
}
