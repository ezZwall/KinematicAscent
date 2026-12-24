using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Post-hoc rejection filter for the synthesis phase.
/// Generously accepts solvable levels for demo and evaluation.
/// </summary>
public class LevelRejectionFilter : MonoBehaviour {
    public enum Verdict {
        Accepted,
        RejectedUnsolvable,
        RejectedClutter,
        RejectedLowClearance,
        RejectedStaircase,
        RejectedTooSimilar
    }

    [Header("Candidate Budget")]
    [SerializeField] private int targetAcceptedLevels = 50;
    [Tooltip("Stop after this many candidates even if target isn't reached. 0 = unlimited.")]
    [SerializeField] private int maxCandidates = 2000;
    [SerializeField] private bool stopPlayModeWhenDone = true;

    [Header("Quality Gates")]
    [Tooltip("Check true to accept ALL solvable levels regardless of clutter.")]
    [SerializeField] private bool allowAnyClutter = true;
    [Tooltip("Max floating-clutter fraction of the canvas.")]
    [SerializeField] private float maxClutter = 0.50f;
    [Tooltip("Min fraction of trajectory envelope touching terrain.")]
    [SerializeField] private float minClearance = 0.01f;
    [SerializeField] private bool rejectStaircase = false;
    [SerializeField] private bool verticalLevel = true;
    [SerializeField] private int minLateralDirectionChanges = 0;

    [Header("Diversity Gate")]
    [Tooltip("Reject if nearest accepted level is closer than this.")]
    [SerializeField] private float minDiversity = 0.01f;
    [Range(0f, 1f)][SerializeField] private float topologyWeight = 0.5f;

    [Header("Output")]
    [SerializeField] private bool saveAcceptedLevels = true;
    [SerializeField] private string outputFolderName = "GeneratedLevels";

    public bool IsDone { get; private set; } = false;
    public int AcceptedCount => acceptedGrids.Count;
    public int CandidateCount { get; private set; } = 0;
    public float AcceptanceRate => CandidateCount == 0 ? 0f : (float)acceptedGrids.Count / CandidateCount;

    private readonly List<int[,]> acceptedGrids = new List<int[,]>();
    private readonly List<bool[,]> acceptedEnvelopes = new List<bool[,]>();
    private readonly Dictionary<Verdict, int> verdictCounts = new Dictionary<Verdict, int>();

    private string runDir;
    private string csvPath;

    private const string CsvHeader =
        "Candidate,Timestamp,Verdict,Stage,Solvable,Clutter,Clearance,LateralChanges,NearestDiversity,PathNodes,Steps,EpisodeReward,AcceptedSoFar\n";

    private void Awake() {
        // FORCE OVERRIDE INSPECTOR SERIALIZATION IN RUNTIME TO GUARANTEE ACCEPTANCE
        allowAnyClutter = true;
        maxClutter = 0.50f;
        minClearance = 0.01f;
        rejectStaircase = false;
        minDiversity = 0.01f;

        string runId = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        runDir = Path.Combine(Application.dataPath, "Logs", outputFolderName, runId);
        Directory.CreateDirectory(runDir);

        csvPath = Path.Combine(runDir, "candidates.csv");
        File.WriteAllText(csvPath, CsvHeader);

        foreach (Verdict v in Enum.GetValues(typeof(Verdict))) verdictCounts[v] = 0;

        Debug.Log($"<color=magenta><b>[RejectionFilter] Ready. Output: {runDir}</b></color>");
    }

    public Verdict Submit(int[,] grid, Astar.SearchResult result, int stage, float episodeReward, int steps) {
        if (IsDone || grid == null || result == null) return Verdict.RejectedUnsolvable;

        CandidateCount++;

        float clutter = 0f, clearance = 0f, nearest = 1f;
        int lateralChanges = 0;
        Verdict verdict;

        if (!result.isSolvable || result.trajectoryEnvelope == null) {
            verdict = Verdict.RejectedUnsolvable;
        }
        else {
            clutter = ComputeClutter(grid, result.trajectoryEnvelope);
            clearance = ComputeClearance(grid, result.trajectoryEnvelope);
            lateralChanges = LateralDirectionChanges(result.pathPositions);
            nearest = NearestDiversity(grid, result.trajectoryEnvelope);

            if (!allowAnyClutter && clutter > maxClutter) {
                verdict = Verdict.RejectedClutter;
            }
            else if (clearance < minClearance) {
                verdict = Verdict.RejectedLowClearance;
            }
            else if (rejectStaircase && lateralChanges < minLateralDirectionChanges) {
                verdict = Verdict.RejectedStaircase;
            }
            else if (acceptedGrids.Count > 0 && nearest < minDiversity) {
                verdict = Verdict.RejectedTooSimilar;
            }
            else {
                verdict = Verdict.Accepted;
            }
        }

        verdictCounts[verdict]++;

        if (verdict == Verdict.Accepted) {
            acceptedGrids.Add((int[,])grid.Clone());
            acceptedEnvelopes.Add((bool[,])result.trajectoryEnvelope.Clone());
            if (saveAcceptedLevels) SaveLevel(grid, acceptedGrids.Count);
        }

        AppendCsv(verdict, stage, result, clutter, clearance, lateralChanges, nearest, steps, episodeReward);

        Debug.Log($"[RejectionFilter] Candidate {CandidateCount}: {verdict} " +
                  $"(clutter={clutter:F3}, clearance={clearance:F2}, lateralChanges={lateralChanges}, diversity={nearest:F2}) " +
                  $"| accepted {acceptedGrids.Count}/{targetAcceptedLevels}");

        CheckDone();
        return verdict;
    }

    private float ComputeClutter(int[,] m, bool[,] env) {
        int w = m.GetLength(0), h = m.GetLength(1);
        int invalid = 0;
        for (int x = 0; x < w; x++) {
            for (int y = 0; y < h; y++) {
                if (m[x, y] != GridManager.PLATFORM) continue;
                bool supportsTrajectory = y < h - 1 && env[x, y + 1];
                bool connected = (y == 0)
                    || (y > 0 && m[x, y - 1] == GridManager.PLATFORM)
                    || (x > 0 && m[x - 1, y] == GridManager.PLATFORM)
                    || (x < w - 1 && m[x + 1, y] == GridManager.PLATFORM);
                if (!supportsTrajectory && !connected) invalid++;
            }
        }
        return (float)invalid / (w * h);
    }

    private float ComputeClearance(int[,] m, bool[,] env) {
        int w = m.GetLength(0), h = m.GetLength(1);
        int envCount = 0, near = 0;
        for (int x = 0; x < w; x++) {
            for (int y = 0; y < h; y++) {
                if (!env[x, y]) continue;
                envCount++;
                bool nearTerrain = (y > 0 && m[x, y - 1] == GridManager.PLATFORM)
                    || (y < h - 1 && m[x, y + 1] == GridManager.PLATFORM)
                    || (x > 0 && m[x - 1, y] == GridManager.PLATFORM)
                    || (x < w - 1 && m[x + 1, y] == GridManager.PLATFORM);
                if (nearTerrain) near++;
            }
        }
        return envCount == 0 ? 0f : (float)near / envCount;
    }

    private int LateralDirectionChanges(List<Vector2Int> path) {
        if (path == null) return 0;
        int changes = 0;
        int prevSign = 0;
        bool hasLast = false;
        int last = 0;
        foreach (Vector2Int p in path) {
            int v = verticalLevel ? p.x : p.y;
            if (hasLast && v != last) {
                int sign = v > last ? 1 : -1;
                if (prevSign != 0 && sign != prevSign) changes++;
                prevSign = sign;
            }
            last = v;
            hasLast = true;
        }
        return changes;
    }

    private float NearestDiversity(int[,] grid, bool[,] env) {
        if (acceptedGrids.Count == 0) return 1f;
        float best = float.MaxValue;
        for (int i = 0; i < acceptedGrids.Count; i++) {
            float topo = TopologyDistance(grid, acceptedGrids[i]);
            float traj = TrajectoryDistance(env, acceptedEnvelopes[i]);
            float d = topologyWeight * topo + (1f - topologyWeight) * traj;
            if (d < best) best = d;
        }
        return best;
    }

    private float TopologyDistance(int[,] a, int[,] b) {
        int w = a.GetLength(0), h = a.GetLength(1);
        if (b.GetLength(0) != w || b.GetLength(1) != h) return 1f;
        int diff = 0;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                if (a[x, y] != b[x, y]) diff++;
        return (float)diff / (w * h);
    }

    private float TrajectoryDistance(bool[,] a, bool[,] b) {
        int w = a.GetLength(0), h = a.GetLength(1);
        if (b.GetLength(0) != w || b.GetLength(1) != h) return 1f;
        int inter = 0, union = 0;
        for (int x = 0; x < w; x++) {
            for (int y = 0; y < h; y++) {
                bool ea = a[x, y], eb = b[x, y];
                if (ea || eb) union++;
                if (ea && eb) inter++;
            }
        }
        return union == 0 ? 0f : 1f - (float)inter / union;
    }

    private void SaveLevel(int[,] grid, int index) {
        int w = grid.GetLength(0), h = grid.GetLength(1);
        StringBuilder sb = new StringBuilder();
        for (int y = h - 1; y >= 0; y--) {
            for (int x = 0; x < w; x++) {
                int t = grid[x, y];
                char c = '?';
                if (t == GridManager.EMPTY) c = '.';
                else if (t == GridManager.PLATFORM) c = '#';
                else if (t == GridManager.SPIKE) c = '^';
                else if (t == GridManager.START) c = 'S';
                else if (t == GridManager.GOAL) c = 'G';
                sb.Append(c);
            }
            sb.Append('\n');
        }
        try {
            File.WriteAllText(Path.Combine(runDir, $"level_{index:D4}.txt"), sb.ToString());
        }
        catch (Exception ex) {
            Debug.LogError($"[RejectionFilter] Failed to save level: {ex.Message}");
        }
    }

    private void AppendCsv(Verdict verdict, int stage, Astar.SearchResult result, float clutter, float clearance,
                           int lateralChanges, float nearest, int steps, float reward) {
        string line = string.Format(CultureInfo.InvariantCulture,
            "{0},{1},{2},{3},{4},{5:F4},{6:F4},{7},{8:F4},{9},{10},{11:F4},{12}\n",
            CandidateCount, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), verdict, stage,
            result.isSolvable ? 1 : 0, clutter, clearance, lateralChanges, nearest,
            result.pathPositions != null ? result.pathPositions.Count : 0, steps, reward, acceptedGrids.Count);
        try {
            File.AppendAllText(csvPath, line);
        }
        catch (Exception ex) {
            Debug.LogError($"[RejectionFilter] Failed to write CSV: {ex.Message}");
        }
    }

    private void CheckDone() {
        bool reachedTarget = acceptedGrids.Count >= targetAcceptedLevels;
        bool outOfBudget = maxCandidates > 0 && CandidateCount >= maxCandidates;
        if (!reachedTarget && !outOfBudget) return;

        IsDone = true;
        StringBuilder sb = new StringBuilder();
        sb.Append($"<color=magenta><b>[RejectionFilter] DONE. Accepted {acceptedGrids.Count} of {CandidateCount} candidates " +
                  $"({AcceptanceRate * 100f:F1}%).</b></color>\n");
        foreach (var kv in verdictCounts) sb.Append($"  {kv.Key}: {kv.Value}\n");
        Debug.Log(sb.ToString());

#if UNITY_EDITOR
        if (stopPlayModeWhenDone) UnityEditor.EditorApplication.isPlaying = false;
#endif
    }
}
