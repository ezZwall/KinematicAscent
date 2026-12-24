using System;
using System.IO;
using UnityEngine;

/// <summary>
/// Metrics & CSV Data Logger for PCGRL Platformer Training.
/// Logs episode-level solvability, curriculum stage, exploration frontier, reward,
/// plus level-structure metrics (max Y, path length, platform/spike counts).
/// Saves CSV output to Assets/Logs/.
/// </summary>
public class MetricsLogger : MonoBehaviour {
    [Header("CSV Output Settings")]
    [SerializeField] private string logFileName = "training_metrics.csv";
    [Tooltip("ON: keep writing to one fixed file across sessions. OFF: new timestamped file every session.")]
    [SerializeField] private bool appendToExisting = false;

    private const string Header =
        "Episode,Timestamp,Stage,IsSolvable,RollingSuccessRate,ExplorationFrontierY,EpisodeReward,StepCount,EpisodeMaxY,PathLength,PlatformCount,SpikeCount\n";

    private string filePath;
    private int totalLoggedEpisodes = 0;
    private bool initialized = false;

    private void Awake() {
        InitializeLogger();
    }

    public void InitializeLogger() {
        string dirPath = Path.Combine(Application.dataPath, "Logs");
        if (!Directory.Exists(dirPath)) {
            Directory.CreateDirectory(dirPath);
        }

        string fileName = appendToExisting
            ? logFileName
            : $"{DateTime.Now:yyyyMMdd_HHmmss}_{logFileName}";

        filePath = Path.Combine(dirPath, fileName);

        if (!File.Exists(filePath)) {
            File.WriteAllText(filePath, Header);
            totalLoggedEpisodes = 0;
            Debug.Log($"<color=cyan><b>[MetricsLogger] CSV created at: {filePath}</b></color>");
        }
        else {
            // Continue the episode count from the existing file (minus the header line)
            try {
                totalLoggedEpisodes = Mathf.Max(0, File.ReadAllLines(filePath).Length - 1);
            }
            catch (Exception) {
                totalLoggedEpisodes = 0;
            }
            Debug.Log($"<color=cyan><b>[MetricsLogger] Appending to existing CSV at: {filePath} (from episode {totalLoggedEpisodes + 1})</b></color>");
        }

        initialized = true;
    }

    /// <summary>
    /// Called from AgentScript.TrackEpisodeEnd at the end of every episode.
    /// </summary>
    public void LogEpisode(int stage, bool isSolvable, float rollingSuccessRate, float explorationFrontierY,
                           float episodeReward, int stepCount, int episodeMaxY, int pathLength,
                           int platformCount, int spikeCount) {
        if (!initialized) {
            InitializeLogger();
        }

        totalLoggedEpisodes++;
        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        int solvableInt = isSolvable ? 1 : 0;

        string csvLine = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "{0},{1},{2},{3},{4:F4},{5:F4},{6:F4},{7},{8},{9},{10},{11}\n",
            totalLoggedEpisodes, timestamp, stage, solvableInt, rollingSuccessRate,
            explorationFrontierY, episodeReward, stepCount, episodeMaxY, pathLength,
            platformCount, spikeCount);

        try {
            File.AppendAllText(filePath, csvLine);
            //Debug.Log($"[MetricsLogger] Logged episode {totalLoggedEpisodes} (solvable={isSolvable}, steps={stepCount}) -> {filePath}");
        }
        catch (Exception ex) {
            Debug.LogError($"[MetricsLogger] Failed to write log entry: {ex.Message}");
        }
    }
}
