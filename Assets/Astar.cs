using System.Collections.Generic;
using UnityEngine;
using StateKey = System.ValueTuple<int, int, int, int, int>;

public class Astar : MonoBehaviour {
    [Header("Grid & World Reference")]
    [SerializeField] private GridManager gridManager;
    [SerializeField] private float cellSize = 1.0f;

    [Header("Platformer Kinematics")]
    [SerializeField] private float vRun = 5.0f;
    [SerializeField] private float jumpVelocity = 9.5f;
    [SerializeField] private float gravity = -22.0f;
    [SerializeField] private float stepDt = 0.02f;
    [SerializeField] private int maxSimStepsPerMove = 10;
    [SerializeField] private float avatarWidth = 0.6f;
    [SerializeField] private float avatarHeight = 0.9f;
    [Tooltip("How far below a platform top the feet may be and still land on it (apex-of-jump tolerance).")]
    [SerializeField] private float ledgeForgiveness = 0.1f;

    [Header("Search Limits")]
    [SerializeField] private int maxIterations = 5000;
    [Tooltip("Warn (once) if a single search takes longer than this many milliseconds.")]
    [SerializeField] private float slowSearchWarnMs = 100f;
    private bool warnedSlow = false;
    [SerializeField] private float positionBucketSize = 0.25f;
    [SerializeField] private float velocityBucketSize = 1.0f;

    //[Header("Debug")]
    //[SerializeField] private bool debugSearch = true; // Prints a summary after every RunSearch call
    [SerializeField] private bool treatStartAsGround = true; // The avatar spawns standing on the START tile

    // Binary min-heap ordered by FCost, then hCost (replaces the O(n) scan of the open list)
    private class NodeHeap {
        private readonly List<Node> items = new List<Node>();
        public int Count { get { return items.Count; } }

        private static bool Less(Node a, Node b) {
            if (a.FCost < b.FCost) return true;
            if (a.FCost > b.FCost) return false;
            return a.hCost < b.hCost;
        }

        public void Push(Node n) {
            items.Add(n);
            int i = items.Count - 1;
            while (i > 0) {
                int p = (i - 1) / 2;
                if (!Less(items[i], items[p])) break;
                Node tmp = items[i]; items[i] = items[p]; items[p] = tmp;
                i = p;
            }
        }

        public Node Pop() {
            Node top = items[0];
            int last = items.Count - 1;
            items[0] = items[last];
            items.RemoveAt(last);
            int count = items.Count;
            int i = 0;
            while (true) {
                int l = 2 * i + 1, r = l + 1, m = i;
                if (l < count && Less(items[l], items[m])) m = l;
                if (r < count && Less(items[r], items[m])) m = r;
                if (m == i) break;
                Node tmp = items[i]; items[i] = items[m]; items[m] = tmp;
                i = m;
            }
            return top;
        }
    }

    public class Node {
        public Vector2 pos;
        public Vector2 vel;
        public bool isGrounded;
        public float gCost;
        public float hCost;
        public Node parent;

        public float FCost => gCost + hCost;
        public Vector2Int Cell => new Vector2Int(Mathf.FloorToInt(pos.x), Mathf.FloorToInt(pos.y));

        public Node(Vector2 pos, Vector2 vel, bool isGrounded, float gCost, float hCost, Node parent = null) {
            this.pos = pos;
            this.vel = vel;
            this.isGrounded = isGrounded;
            this.gCost = gCost;
            this.hCost = hCost;
            this.parent = parent;
        }
    }

    public class SearchResult {
        public bool isSolvable;
        public Vector3 bestWorldPos;
        public List<Vector2Int> pathPositions = new List<Vector2Int>();
        public bool[,] trajectoryEnvelope;
        public int maxReachedX;
        public float maxReachedY;
    }

    public SearchResult RunSearch(Vector2Int startPos, Vector2Int goalPos) {
        if (gridManager == null) {
            gridManager = GetComponentInParent<GridManager>();
        }

        int[,] grid = gridManager != null ? gridManager.GetGridMatrix() : null;
        if (grid == null) {
            //if (debugSearch) Debug.LogWarning("[A*] Aborted: GridManager or grid matrix is null.");
            return new SearchResult { isSolvable = false };
        }

        int width = grid.GetLength(0);
        int height = grid.GetLength(1);

        SearchResult result = new SearchResult {
            isSolvable = false,
            trajectoryEnvelope = new bool[width, height],
            maxReachedX = startPos.x
        };

        if (width <= 0 || height <= 0 || !IsInBounds(startPos.x, startPos.y, width, height) || !IsInBounds(goalPos.x, goalPos.y, width, height)) {
            //if (debugSearch) Debug.LogWarning($"[A*] Aborted: start {startPos} or goal {goalPos} out of bounds for grid {width}x{height}.");
            return result;
        }

        Vector2 startCellPos = new Vector2(startPos.x + 0.5f, startPos.y + 1.0f);
        Vector2 goalTopPos = new Vector2(goalPos.x + 0.5f, goalPos.y + 1.0f);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        NodeHeap openList = new NodeHeap();
        Dictionary<StateKey, float> bestGCost = new Dictionary<StateKey, float>();

        Node startNode = new Node(startCellPos, Vector2.zero, true, 0f, Vector2.Distance(startCellPos, goalTopPos));
        openList.Push(startNode);
        bestGCost[GetStateKey(startNode)] = 0f;

        Node bestNode = startNode;
        Node bestReachNode = startNode;
        result.maxReachedY = startCellPos.y;

        int iterations = 0;
        while (openList.Count > 0 && iterations < maxIterations) {
            iterations++;

            Node current = openList.Pop();

            int clampedCellX = Mathf.Clamp(current.Cell.x, 0, width - 1);
            if (clampedCellX > result.maxReachedX) {
                result.maxReachedX = clampedCellX;
            }
            if (current.pos.y > result.maxReachedY) {
                result.maxReachedY = current.pos.y;
                bestReachNode = current;
            }

            if (HasReachedGoal(current, goalPos, width, height)) {
                result.isSolvable = true;
                bestNode = current;
                break;
            }

            foreach (Node next in GetKinematicSuccessors(current, grid, width, height, goalPos, goalTopPos, out bool reachedGoalInStep, out Node goalNode)) {
                if (reachedGoalInStep && goalNode != null) {
                    result.isSolvable = true;
                    bestNode = goalNode;
                    break;
                }

                if (HasReachedGoal(next, goalPos, width, height)) {
                    result.isSolvable = true;
                    bestNode = next;
                    break;
                }

                StateKey key = GetStateKey(next);
                if (bestGCost.TryGetValue(key, out float existingG) && existingG <= next.gCost) {
                    continue;
                }
                bestGCost[key] = next.gCost;
                openList.Push(next);
            }

            if (result.isSolvable) {
                break;
            }
        }

        Node traceTarget = result.isSolvable ? bestNode : bestReachNode;
        result.bestWorldPos = CellSpaceToSceneWorld(traceTarget.pos);

        Node trace = traceTarget;
        while (trace != null) {
            result.pathPositions.Add(trace.Cell);

            int minX = Mathf.Clamp(Mathf.FloorToInt(trace.pos.x - avatarWidth * 0.5f), 0, width - 1);
            int maxX = Mathf.Clamp(Mathf.FloorToInt(trace.pos.x + avatarWidth * 0.5f), 0, width - 1);
            int minY = Mathf.Clamp(Mathf.FloorToInt(trace.pos.y), 0, height - 1);
            int maxY = Mathf.Clamp(Mathf.FloorToInt(trace.pos.y + avatarHeight), 0, height - 1);

            for (int x = minX; x <= maxX; x++) {
                for (int y = minY; y <= maxY; y++) {
                    result.trajectoryEnvelope[x, y] = true;
                }
            }
            trace = trace.parent;
        }

        result.pathPositions.Reverse();

        if (!warnedSlow && sw.ElapsedMilliseconds > slowSearchWarnMs) {
            warnedSlow = true;
            //Debug.LogWarning($"[A*] Slow search: {sw.ElapsedMilliseconds} ms ({iterations} iterations). Lower Max Iterations on the Astar component to speed up training.");
        }

        //if (debugSearch) {
        //string reason;
        //if (result.isSolvable) reason = "GOAL REACHED";
        //else if (openList.Count == 0) reason = "open list exhausted (no more reachable states)";
        //else reason = "hit maxIterations cap";

        //Debug.Log(
        //$"[A*] solvable={result.isSolvable} | time={sw.ElapsedMilliseconds}ms | reason={reason} | iterations={iterations}/{maxIterations} | open={openList.Count} | " +
        //$"maxReachedY={result.maxReachedY:F2} (goalTopY={goalTopPos.y:F2}) | maxReachedX={result.maxReachedX} | " +
        //$"best node=({traceTarget.pos.x:F2},{traceTarget.pos.y:F2}) grounded={traceTarget.isGrounded} | " +
        //$"pathNodes={result.pathPositions.Count} | start={startPos} goal={goalPos}");
        //}

        return result;
    }

    private List<Node> GetKinematicSuccessors(
        Node current,
        int[,] grid,
        int width,
        int height,
        Vector2Int goalPos,
        Vector2 goalTopPos,
        out bool reachedGoal,
        out Node goalNode
    ) {
        reachedGoal = false;
        goalNode = null;

        List<Node> successors = new List<Node>();
        float[] horizSpeeds = {
            -vRun,
            -vRun * 0.5f,
            0f,
            vRun * 0.5f,
            vRun
        };

        foreach (float speedX in horizSpeeds) {
            if (current.isGrounded) {
                Node walkNext = SimulateStep(current, speedX, false, grid, width, height, goalPos, goalTopPos, out bool walkGoal);
                if (walkNext != null) {
                    successors.Add(walkNext);
                    if (walkGoal && !reachedGoal) {
                        reachedGoal = true;
                        goalNode = walkNext;
                    }
                }

                Node jumpNext = SimulateStep(current, speedX, true, grid, width, height, goalPos, goalTopPos, out bool jumpGoal);
                if (jumpNext != null) {
                    successors.Add(jumpNext);
                    if (jumpGoal && !reachedGoal) {
                        reachedGoal = true;
                        goalNode = jumpNext;
                    }
                }
            }
            else {
                Node airNext = SimulateStep(current, speedX, false, grid, width, height, goalPos, goalTopPos, out bool airGoal);
                if (airNext != null) {
                    successors.Add(airNext);
                    if (airGoal && !reachedGoal) {
                        reachedGoal = true;
                        goalNode = airNext;
                    }
                }
            }
        }

        return successors;
    }

    private Node SimulateStep(
        Node current,
        float targetSpeedX,
        bool triggerJump,
        int[,] grid,
        int width,
        int height,
        Vector2Int goalPos,
        Vector2 goalTopPos,
        out bool reachedGoal
    ) {
        reachedGoal = false;

        Vector2 simPos = current.pos;
        Vector2 simVel = current.vel;
        bool grounded = current.isGrounded;

        simVel.x = targetSpeedX;
        if (triggerJump && grounded) {
            simVel.y = jumpVelocity;
            grounded = false;
        }

        float totalMoved = 0f;
        float halfW = avatarWidth * 0.5f;
        const float eps = 0.001f;

        for (int s = 0; s < maxSimStepsPerMove; s++) {
            if (!grounded) {
                simVel.y += gravity * stepDt;
            }

            Vector2 prevPos = simPos;
            Vector2 nextPos = simPos + simVel * stepDt;

            int minX = Mathf.FloorToInt(nextPos.x - halfW);
            int maxX = Mathf.FloorToInt(nextPos.x + halfW);
            int minY = Mathf.FloorToInt(nextPos.y);
            int maxY = Mathf.FloorToInt(nextPos.y + avatarHeight);

            if (minX < 0 || maxX >= width || nextPos.y < 0f || nextPos.y > height) {
                return null;
            }

            int clampedMinY = Mathf.Clamp(minY, 0, height - 1);
            int clampedMaxY = Mathf.Clamp(maxY, 0, height - 1);

            for (int x = minX; x <= maxX; x++) {
                for (int y = clampedMinY; y <= clampedMaxY; y++) {
                    if (grid[x, y] == GridManager.SPIKE) {
                        return null;
                    }
                }
            }

            // Landing: only onto a tile top the feet were already (almost) above, using the same
            // edge tolerance as the collision test. No climbing up through a platform.
            if (simVel.y <= 0.25f) {
                int landMinX = Mathf.Clamp(Mathf.FloorToInt(nextPos.x - halfW + eps), 0, width - 1);
                int landMaxX = Mathf.Clamp(Mathf.FloorToInt(nextPos.x + halfW - eps), 0, width - 1);
                int footCheckY = Mathf.Clamp(Mathf.FloorToInt(nextPos.y - 0.05f), 0, height - 1);
                int nearY = Mathf.Clamp(Mathf.FloorToInt(nextPos.y + 0.1f), 0, height - 1);
                bool landed = false;

                for (int x = landMinX; x <= landMaxX && !landed; x++) {
                    for (int y = footCheckY; y <= nearY; y++) {
                        if (IsTopSurfaceTile(grid[x, y], x, y, goalPos)) {
                            float tileTop = y + 1.0f;
                            if (prevPos.y >= tileTop - ledgeForgiveness && nextPos.y <= tileTop + 0.05f && nextPos.y >= tileTop - 0.75f) {
                                nextPos.y = tileTop;
                                simVel.y = 0f;
                                grounded = true;
                                landed = true;
                                break;
                            }
                        }
                    }
                }
            }

            // Solid collision: platform / goal / start tiles block the body.
            // The avatar can't pass up through a platform from below or walk through its side.
            if (OverlapsSolid(nextPos, grid, width, height, goalPos)) {
                Vector2 xOnly = new Vector2(nextPos.x, prevPos.y);
                Vector2 yOnly = new Vector2(prevPos.x, nextPos.y);
                if (!OverlapsSolid(xOnly, grid, width, height, goalPos)) {
                    nextPos = xOnly;          // vertical motion blocked (head bump)
                    simVel.y = 0f;
                }
                else if (!OverlapsSolid(yOnly, grid, width, height, goalPos)) {
                    nextPos = yOnly;          // horizontal motion blocked (wall)
                    simVel.x = 0f;
                }
                else {
                    nextPos = prevPos;
                    simVel.x = 0f;
                    simVel.y = 0f;
                }
            }

            if (grounded && !HasGroundSupport(nextPos, grid, width, height, goalPos)) {
                grounded = false;
            }

            totalMoved += Vector2.Distance(prevPos, nextPos);
            simPos = nextPos;

            Node subNode = new Node(simPos, simVel, grounded, current.gCost + stepDt * (s + 1), Vector2.Distance(simPos, goalTopPos), current);
            if (HasReachedGoal(subNode, goalPos, width, height)) {
                reachedGoal = true;
                return subNode;
            }
        }

        float stepCost = Mathf.Max(stepDt * maxSimStepsPerMove, totalMoved / Mathf.Max(0.1f, Mathf.Max(Mathf.Abs(targetSpeedX), vRun)));
        return new Node(simPos, simVel, grounded, current.gCost + stepCost, Vector2.Distance(simPos, goalTopPos), current);
    }

    private bool IsTopSurfaceTile(int tileType, int x, int y, Vector2Int goalPos) {
        return tileType == GridManager.PLATFORM || tileType == GridManager.GOAL || (x == goalPos.x && y == goalPos.y)
            || (treatStartAsGround && tileType == GridManager.START);
    }

    private bool IsInBounds(int x, int y, int width, int height) {
        return x >= 0 && x < width && y >= 0 && y < height;
    }

    // True if the avatar's body box at 'pos' (feet position) overlaps any solid tile.
    // Tiny epsilons stop standing exactly on a tile top / touching a tile edge from counting as overlap.
    private bool OverlapsSolid(Vector2 pos, int[,] grid, int width, int height, Vector2Int goalPos) {
        const float eps = 0.001f;
        float halfW = avatarWidth * 0.5f;
        int minX = Mathf.FloorToInt(pos.x - halfW + eps);
        int maxX = Mathf.FloorToInt(pos.x + halfW - eps);
        int minY = Mathf.FloorToInt(pos.y + eps);
        int maxY = Mathf.FloorToInt(pos.y + avatarHeight - eps);

        for (int x = minX; x <= maxX; x++) {
            if (x < 0 || x >= width) continue;
            for (int y = minY; y <= maxY; y++) {
                if (y < 0 || y >= height) continue;
                if (IsTopSurfaceTile(grid[x, y], x, y, goalPos)) {
                    return true;
                }
            }
        }
        return false;
    }

    private bool IsSolidTile(int tileType) {
        return tileType == GridManager.PLATFORM || tileType == GridManager.GOAL;
    }

    private bool HasGroundSupport(Vector2 pos, int[,] grid, int width, int height, Vector2Int goalPos) {
        const float eps = 0.001f;
        float halfW = avatarWidth * 0.5f;
        int minX = Mathf.Clamp(Mathf.FloorToInt(pos.x - halfW + eps), 0, width - 1);
        int maxX = Mathf.Clamp(Mathf.FloorToInt(pos.x + halfW - eps), 0, width - 1);
        int belowY = Mathf.FloorToInt(pos.y - 0.05f);

        if (belowY < 0) {
            return true;
        }
        if (belowY >= height) {
            return false;
        }

        for (int x = minX; x <= maxX; x++) {
            if (IsTopSurfaceTile(grid[x, belowY], x, belowY, goalPos)) {
                return true;
            }
        }
        return false;
    }

    private bool HasReachedGoal(Node node, Vector2Int goalPos, int width, int height) {
        if (!IsInBounds(goalPos.x, goalPos.y, width, height)) {
            return false;
        }

        float halfW = avatarWidth * 0.5f;
        bool withinGoalX = (node.pos.x + halfW) >= goalPos.x && (node.pos.x - halfW) <= (goalPos.x + 1.0f);
        float goalTopY = goalPos.y + 1.0f;
        bool onGoalTopY = Mathf.Abs(node.pos.y - goalTopY) <= 0.1f;

        return node.isGrounded && withinGoalX && onGoalTopY;
    }

    private StateKey GetStateKey(Node node) {
        int px = Mathf.RoundToInt(node.pos.x / positionBucketSize);
        int py = Mathf.RoundToInt(node.pos.y / positionBucketSize);
        int vx = Mathf.RoundToInt(node.vel.x / velocityBucketSize);
        int vy = Mathf.RoundToInt(node.vel.y / velocityBucketSize);
        int g = node.isGrounded ? 1 : 0;
        return (px, py, vx, vy, g);
    }

    private Vector3 CellSpaceToSceneWorld(Vector2 cellPos) {
        Vector3 localPos = new Vector3(cellPos.x * cellSize, cellPos.y * cellSize, 0f);
        if (gridManager != null) {
            return gridManager.transform.TransformPoint(localPos);
        }
        return transform.TransformPoint(localPos);
    }
}