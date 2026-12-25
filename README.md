# Kinematic Ascent
### Physics-Aware Procedural Content Generation for Vertical Platformers

Kinematic Ascent is a procedural content generation (PCG) framework for 2D vertical platformers. It combines Proximal Policy Optimization (PPO) with a custom physics-aware Kinematic A* pathfinding system to generate structurally diverse and physically traversable platforming levels.

Unlike conventional grid-based procedural generation approaches, Kinematic Ascent integrates discrete level construction with continuous character movement physics. Generated environments are evaluated using a physics-aware navigation model to determine whether platforms are physically reachable and whether a valid traversal route exists between the starting position and the goal.

The framework also incorporates a parallel rejection-filtering pipeline to identify repetitive layouts and improve structural diversity across generated levels.

## Project Information

| Category | Details |
|---|---|
| Project | Kinematic Ascent |
| Engine | Unity |
| Language | C# |
| Reinforcement Learning | Proximal Policy Optimization (PPO) |
| Pathfinding | Physics-Aware Kinematic A* |
| Application | 2D Vertical Platformers |
| Playable Demo | [Itch.io](https://ezunitygames.itch.io/kinematic-ascent) |

## Controls

| Key | Action |
|---|---|
| `N` | Load next level |
| `P` | Load previous level |
| `R` | Restart current level |
| `Left Arrow` | Move left |
| `Right Arrow` | Move right |
| `Space` | Jump |

## Key Features

### Reinforcement Learning-Based Level Generation

Uses a PPO agent to autonomously construct platforming environments through discrete grid-editing actions. The agent learns platform placement strategies through reward signals that encourage reachability, vertical progression, and structural diversity.

### Physics-Aware Pathfinding

Integrates a custom Kinematic A* solver that evaluates movement using continuous gravity, initial jump velocity, horizontal movement speed, and collision constraints.

### Trajectory-Based Observations

Converts simulated character trajectories into spatial observation channels. These representations provide the PPO agent with information about reachable regions, potential landing zones, and movement constraints.

### Solvability Verification

Evaluates generated environments using a physics-aware reachability model to ensure that valid traversal routes exist between the starting position and the goal.

### Parallel Rejection Filtering

Uses trajectory overlap and structural similarity metrics to identify repetitive or low-quality layouts before accepting generated levels.

### Curriculum Learning

Progressively transitions the PPO agent from scaffold-assisted environments to fully autonomous level construction.

### Procedural Level Diversity

Encourages alternative platform arrangements and reduces repetitive structural patterns, including overly predictable staircase configurations.

---

## System Architecture

Kinematic Ascent coordinates three primary subsystems:

1. **PPO Level Editor:** Generates and modifies level geometry through discrete actions.
2. **Kinematic A* Pathfinder:** Simulates player movement and evaluates physical traversability.
3. **Parallel Rejection Filter:** Evaluates solvability and structural diversity before accepting generated levels.

### Architecture Overview

```text
                 +---------------------------+
                 |         PPO Agent         |
                 |       AgentScript.cs      |
                 +-------------+-------------+
                               |
                               | Discrete Actions
                               v
                 +---------------------------+
                 |     2D Grid Environment   |
                 |       GridManager.cs      |
                 +-------------+-------------+
                               |
                               | Updated Level State
                               v
                 +---------------------------+
                 |    Kinematic A* Pathfinder|
                 |          Astar.cs          |
                 +-------------+-------------+
                               |
                               | Trajectory Evaluation
                               v
                 +---------------------------+
                 |  Solvability & Diversity   |
                 |        Verification       |
                 +-------------+-------------+
                               |
                               v
                 +---------------------------+
                 |      Rejection Filter     |
                 |  LevelRejectionFilter.cs  |
                 +-------------+-------------+
                               |
                    +----------+----------+
                    |                     |
                  Accept                Reject
                    |                     |
                    v                     v
             Valid Level           Regenerate Level
                    |
                    v
             Level Repository
