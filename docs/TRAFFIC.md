# Traffic, pedestrians and junctions

How a designer authors the AI network on a chunk, and which numbers must stay consistent between `AIConfig`,
`VehicleConfig` and `WorldConfig`. The module is deliberately plain C#: `LaneGraph`, `CarFollower`,
`TrafficSimulator`, `PedestrianAgent`, `TrafficLight` and `Junction` have no scene dependency, so the edits below are
about geometry and tuning, not about components to drag around.

## 1. Lanes

A lane is a **directed** segment between two nodes. There is no two-way lane: the opposite direction is a second
segment on the next lane id. A one-way street is therefore one segment per block; a two-way street is two.

| Rule | Why |
|---|---|
| Node at every kerb line, not at the stop line | the stop line is a *point on the segment* (`Length - 1 m`), so a junction can move without re-splitting the lane |
| Segment length 8 m minimum, 120 m maximum | shorter than 8 m the follower's 35 m look-ahead skips a whole block; longer than 120 m the curvature estimate stops making sense |
| Curvature authored per segment, 0 for straight | the controller caps curve speed at `sqrt(lateralAccelerationLimit / curvature)`, so a wrong value is felt as an unrealistically slow or fast corner, never as a physics glitch |
| Successors only forwards, never back onto `From` | `LaneGraph.BestSuccessor` rejects any successor whose `To` equals the current `From`, so a dead end stops the car instead of routing a U-turn down a one-way lane |
| Lane id unique within a road, `+1` for the reverse | the spawner and the kinematic set key on `(chunk, laneId, segment)` to pick a free slot |

**Lane width.** `AIConfig.laneWidth` is 3.2 m. `VehicleConfig.trackWidth` is 1.58 m, so a car leaves 0.81 m each side —
enough for a door to open without the kinematic set clipping the kerb. A lane narrower than
`trackWidth + 1.2 m` (2.78 m) is a bug: the full set will visually straddle the centre line.

Speed limits: `laneSpeedLimit` 13.9 m/s (50 km/h) for streets, `arterialSpeedLimit` 19.4 m/s (70 km/h) for the ring
road. Author the limit per segment; the controller takes the lower of the posted limit and the curve cap.

### Junction authoring

A four-way is four approach segments ending at one shared node, each linked to the three exits (straight, left, right).
`LaneGraph.Link(approach, straight, left, right)`; the router picks the straightest exit for through traffic and
`SuccessorForTurn` picks a specific one when a route needs it.

- Approaches are grouped in pairs: opposing approaches share a signal group (0 and 2, 1 and 3 in a four-way).
- `Junction.SetApproach(approach, stopSegment, exitSegment, group)` must be called for every approach, or that approach
  is permanently red (`UnknownApproach`).
- A junction box is 12 m long at our block scale: the approach segment ends at the kerb line, the exit segment starts
  12 m beyond it.

### Signal timings

Default cycle per group: green 8 s (extendable to 30 s under demand), amber 3 s, all-red 2 s. With two groups that is a
26 s cycle and a guaranteed 2 s in which **no** group has green; the tests assert that window on every switch. The
all-red must be at least the box crossing time:

    allRedClearanceSeconds >= boxLength / typicalApproachSpeed

12 m at 8 m/s is 1.5 s, so 2 s is the floor with margin.

## 2. Car following

IDM, one acceleration per vehicle per frame:

    v0   = min(laneLimit, sqrt(aLat / curvature))
    s*   = s0 + max(0, v*T + v*Δv / (2*sqrt(a*b)))
    a    = a * (1 - (v/v0)^4 - (s*/s)^2)

with `s0 = minimumGap` (2 m), `T = safeHeadwaySeconds` (1.4 s), `a = comfortableAcceleration` (1.6 m/s²),
`b = brakingDeceleration` (3 m/s²), and `s` the bumper-to-bumper gap. A red light or a blocked exit is a stop-line
clamp: `a = min(a, -v² / (2 * room))`, so the car stops *on* the line instead of near it. The controller's hard brake is
1.5 × `b`; nothing else may exceed it.

Measured in the platoon test (8 cars, 60 s, leader stops at a light): minimum gap **1.997 m**, no overlap, the tail
queues behind the leader.

## 3. Junction rule (deadlock freedom)

> A vehicle may enter the box only when the box is empty **and** its exit lane has room.

That is the whole rule, and it is what makes the junction deadlock-free: a vehicle never holds the box while waiting for
a lane it cannot enter, so no wait-for cycle can form. There is no timeout and no priority reversal. If the exit is
blocked the vehicle waits at the stop line, and the signal controller holds the green rather than releasing the next
group into a full box.

## 4. Budget

| Item | Default | Where |
|---|---|---|
| Full simulation | 8 vehicles | `AIConfig.maxSimulatedVehicles` |
| Kinematic replay | 24 vehicles | `AIConfig.maxKinematicVehicles` |
| Pedestrians | 24 | `AIConfig.maxPedestrians` |
| AI main-thread budget | 0.5 ms/frame | `AIConfig.aiBudgetMsPerFrame` |
| Modelled cost, full vehicle | 0.06 ms | `AIConfig.costPerSimulatedVehicleMs` |
| Modelled cost, pedestrian | 0.004 ms | `AIConfig.costPerPedestrianMs` |

0.5 ms at 0.06 ms/car fits the whole full set (8 × 0.06 = 0.48 ms) with 0.02 ms spare. If the full set ever grows,
`AiBudget.Take` slices it round-robin so every car is stepped at least once every ceil(count / fits) frames — no
vehicle starves, the far ones just update at a lower rate. This is the AI's slice of the 8 ms CPU budget in
`docs/PERF-BUDGET.md`; the rest belongs to streaming (2 ms) and physics (2 ms).

## 5. Distances against `WorldConfig`

| AI number | Value | Must stay consistent with |
|---|---|---|
| `spawnRadius` | 120 m | below `WorldConfig.lod1Distance` (60 m) + impostor range; cars must appear before the chunk LOD they ride on |
| `despawnRadius` | 180 m | below `WorldConfig.cullDistance` (900 m), above `lod2Distance` (140 m), so a car is never removed while its chunk is still high-detail |
| `spawnHysteresis` | 8 m | band is 112–128 m |
| `despawnHysteresis` | 12 m | band is 168–192 m |

Both radii fit inside one chunk (`chunkSize` 256 m), so a camera standing on a chunk corner still sees traffic on the
neighbouring block without the AI ever touching more than the resident set.

## 6. Pedestrians

Paths are authored as waypoints on the pavement, with a crossing flag on the waypoint at the kerb. A walker stops there
for `crossingWaitSeconds` (1.5 s) once the crossing is green, steers around neighbours inside
`pedestrianAvoidRadius` (1.6 m), and may never change heading faster than
`maxTurnRateDegreesPerSecond` (240°/s). No navmesh is baked: a path is a `Vector3[]` copied once at spawn.

## 7. What still needs Unity

The logic above is covered by EditMode tests against a shim. Still to verify in the editor: `TrafficDirector.Update`
lifecycle and `Time.deltaTime`, the real cost of `Reselect` on a full 256-point registry (the model says 0 B, the
profiler says whether the model is right), vehicle view pooling against the spawn-point indices, and the visual
continuity when a car crosses the 112 m promotion band.
