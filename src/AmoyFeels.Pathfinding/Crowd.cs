using AmoyFeels.Numerics;

namespace AmoyFeels.Pathfinding;

/// <summary>
/// Crowd-level LOCAL AVOIDANCE (ORCA-lite by deterministic velocity sampling): each frame
/// every agent picks a velocity near its <see cref="CrowdAgent.PreferredVelocity"/> that keeps
/// clearance from neighbors and static obstacles, then integrates its position. Pair it with
/// <see cref="Pathfinder"/> + <see cref="PathSmoother"/> for global routing — the crowd only
/// avoids, it never plans.
///
/// <para><b>Algorithm (documented honestly — this is velocity sampling, not full ORCA):</b>
/// for each agent a fixed, deterministic candidate set is generated around the preferred
/// velocity (direction fan at 0°, ±step, ±2·step, ±3·step × two speed tiers, plus a stop
/// candidate). Each candidate is scored: squared deviation from the preferred velocity,
/// squared clearance violation against neighbors (predicted TIME OF CLOSEST APPROACH within
/// <see cref="AvoidanceParams.LookaheadSeconds"/> versus the radii sum plus a comfort margin —
/// each side is predicted along its PREFERRED velocity, so blame is reciprocal and escaping
/// sideways is rewarded even mid-overlap), and a flat penalty
/// when the swept segment leaves the eroded navgrid. The lowest-score candidate wins
/// (ties → lowest candidate index, so symmetric head-on pairs consistently pass on opposite
/// sides). Velocity is clamped to <see cref="CrowdAgent.MaxSpeed"/>.</para>
///
/// <para><b>Known limits (by design, v1):</b> local minima are possible (an agent can be
/// herded into a corner by avoidance alone) — re-plan with A* when progress stalls;
/// dense opposing flows can deadlock; agents are discs (radius), not oriented shapes.</para>
///
/// <para><b>Determinism contract:</b> same agent states + same deltas → same results.
/// Agents update in ascending index order over a velocity SNAPSHOT (agent i never sees
/// agent j's brand-new velocity, so ordering cannot leak into results); neighbor lists are
/// sorted ascending; the candidate set and score ties are fixed as above. No randomness,
/// no wall clock.</para>
///
/// <para><b>Zero allocation in <see cref="Update"/> after warmup:</b> the spatial hash
/// (counting sort over navgrid cells), velocity snapshot, neighbor list and candidate buffer
/// are reused arrays allocated at <see cref="AddAgent"/> / first Update.</para>
///
/// <para><b>Threading:</b> single-threaded Update (jobs integration is optional later).</para>
/// </summary>
public sealed class Crowd
{
    const int MaxCandidateSlots = 32;

    /// <summary>The navgrid obstacles are checked against (the crowd erodes it per agent radius).</summary>
    public NavGrid Grid { get; }

    /// <summary>Avoidance tuning. Setting it to <c>default</c> restores <see cref="AvoidanceParams.Default"/>.</summary>
    public AvoidanceParams Parameters
    {
        get => _parameters;
        set => _parameters = value.Normalized();
    }

    CrowdAgent[] _agents = new CrowdAgent[8];
    int _count;
    float _maxRadius;
    float _maxSpeed;
    NavGrid? _obstacleGrid;
    AvoidanceParams _parameters;

    // Reused working buffers (warmup allocations only).
    float2[] _velSnapshot = new float2[8];
    int[] _bucketStart = [];
    int[] _bucketItems = new int[8];
    readonly int[] _neighbors = new int[256];
    readonly float2[] _candidates = new float2[MaxCandidateSlots];

    /// <summary>Creates a crowd over <paramref name="grid"/> (pass <c>default</c> parameters for the defaults).</summary>
    public Crowd(NavGrid grid, AvoidanceParams parameters = default)
    {
        Grid = grid ?? throw new ArgumentNullException(nameof(grid));
        _parameters = parameters.Normalized();
    }

    /// <summary>Number of agents added so far.</summary>
    public int AgentCount => _count;

    /// <summary>Agent at <paramref name="index"/> (insertion order). Throws when out of range.</summary>
    public CrowdAgent AgentAt(int index)
    {
        if ((uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"index must be in [0, {_count}).");
        return _agents[index];
    }

    /// <summary>
    /// Adds an agent and returns it. This is WARMUP — it may allocate; steady-state
    /// <see cref="Update"/> calls do not. <see cref="CrowdAgent.PreferredVelocity"/> starts at zero.
    /// </summary>
    public CrowdAgent AddAgent(float2 position, float radius, float maxSpeed)
    {
        if (radius <= 0f)
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "Radius must be positive.");
        if (maxSpeed <= 0f)
            throw new ArgumentOutOfRangeException(nameof(maxSpeed), maxSpeed, "Max speed must be positive.");

        if (_count == _agents.Length)
        {
            Array.Resize(ref _agents, _count * 2);
            Array.Resize(ref _velSnapshot, _count * 2);
        }
        if (_count == _bucketItems.Length)
            Array.Resize(ref _bucketItems, _count * 2);
        if (_count + 1 > _neighbors.Length)
            throw new InvalidOperationException($"Crowd supports at most {_neighbors.Length} agents.");

        var agent = new CrowdAgent(position, radius, maxSpeed);
        _agents[_count++] = agent;
        _maxRadius = MathF.Max(_maxRadius, radius);
        _maxSpeed = MathF.Max(_maxSpeed, maxSpeed);
        _obstacleGrid = null; // rebuild on next Update (NavGrid caches per radius)
        return agent;
    }

    /// <summary>
    /// One avoidance + integration step. Advances every enabled agent:
    /// velocity = best candidate near its preferred velocity, position += velocity·delta.
    /// Zero allocation after warmup.
    /// </summary>
    public void Update(float delta)
    {
        if (_count == 0 || delta <= 0f)
            return;

        _obstacleGrid ??= Grid.Eroded(_maxRadius);
        var obstacleGrid = _obstacleGrid;

        // Velocity snapshot: every agent reasons about the SAME pre-update velocities,
        // so update order cannot leak into the result (reciprocal, deterministic).
        for (var i = 0; i < _count; i++)
            _velSnapshot[i] = _agents[i].Velocity;

        BuildSpatialHash();
        // Neighbor ring must cover the avoidance LOOKAHEAD, not just the bodies: agents that
        // will interact within LookaheadSeconds must already be neighbors when they are still
        // far apart (2× because a pair can close at the sum of their speeds).
        var ring = Math.Max(1, (int)MathF.Ceiling(
            (2f * _maxRadius + 2f * _maxSpeed * _parameters.LookaheadSeconds) / Grid.CellSize));

        for (var i = 0; i < _count; i++)
        {
            var agent = _agents[i];
            if (!agent.Enabled)
                continue;

            var chosen = ChooseVelocity(i, agent, obstacleGrid, ring);
            agent.Velocity = chosen;
            agent.Position = new float2(
                agent.Position.X + chosen.X * delta,
                agent.Position.Y + chosen.Y * delta);
        }
    }

    float2 ChooseVelocity(int index, CrowdAgent agent, NavGrid obstacleGrid, int ring)
    {
        var pref = agent.PreferredVelocity;
        var prefSpeed = MathF.Sqrt(pref.X * pref.X + pref.Y * pref.Y);
        if (prefSpeed <= 1e-4f)
            return default; // documented: zero preference = stop dead (ramp pref for smooth stops)

        var maxSpeed = agent.MaxSpeed;
        var baseSpeed = MathF.Min(prefSpeed, maxSpeed);
        var dirX = pref.X / prefSpeed;
        var dirY = pref.Y / prefSpeed;

        // Fixed candidate order (ties resolve to the lowest index): stop first, then the
        // angle fan (0°, +step, -step, +2·step, ...) each at full and slow speed.
        var count = 0;
        _candidates[count++] = default;
        var step = _parameters.AngleStepDegrees * (MathF.PI / 180f);
        for (var ringIdx = 0; ringIdx <= 3; ringIdx++)
        {
            var signs = ringIdx == 0 ? 1 : 2;
            for (var s = 0; s < signs; s++)
            {
                var dirSign = s == 0 ? 1 : -1;
                var angle = ringIdx * step * dirSign;
                var cos = MathF.Cos(angle);
                var sin = MathF.Sin(angle);
                var fx = dirX * cos - dirY * sin;
                var fy = dirX * sin + dirY * cos;
                _candidates[count++] = new float2(fx * baseSpeed, fy * baseSpeed);
                _candidates[count++] = new float2(fx * baseSpeed * _parameters.SlowSpeedFraction,
                                                  fy * baseSpeed * _parameters.SlowSpeedFraction);
            }
        }

        var horizon = _parameters.LookaheadSeconds;
        var neighbours = CollectNeighbors(index, agent, ring);

        var bestIndex = 0;
        var bestScore = float.PositiveInfinity;
        for (var c = 0; c < count; c++)
        {
            var candidate = _candidates[c];
            var score = ScoreCandidate(candidate, pref, agent, obstacleGrid, horizon, neighbours);
            if (score < bestScore)
            {
                bestScore = score;
                bestIndex = c;
            }
        }

        var chosen = _candidates[bestIndex];
        var speed = MathF.Sqrt(chosen.X * chosen.X + chosen.Y * chosen.Y);
        if (speed > maxSpeed)
        {
            var scale = maxSpeed / speed;
            chosen = new float2(chosen.X * scale, chosen.Y * scale);
        }
        return chosen;
    }

    float ScoreCandidate(float2 candidate, float2 pref, CrowdAgent agent, NavGrid obstacleGrid,
        float horizon, ReadOnlySpan<int> neighbours)
    {
        var dx = candidate.X - pref.X;
        var dy = candidate.Y - pref.Y;
        var score = _parameters.DeviationWeight * (dx * dx + dy * dy);

        // Obstacle lookahead: the swept segment must stay on the eroded grid.
        var end = new float2(
            agent.Position.X + candidate.X * horizon,
            agent.Position.Y + candidate.Y * horizon);
        if (!obstacleGrid.HasLineOfSight(agent.Position, end))
            score += _parameters.ObstacleWeight;

        // Reciprocal neighbor clearance by TIME OF CLOSEST APPROACH: each side is predicted
        // along its PREFERRED velocity (its intent; current velocity when preference is zero),
        // so both share the blame for a predicted violation, and candidates that escape sideways
        // are correctly rewarded even when the pair is already too close.
        for (var n = 0; n < neighbours.Length; n++)
        {
            var j = neighbours[n];
            var other = _agents[j];
            var otherVel = other.PreferredVelocity;
            if (otherVel.X * otherVel.X + otherVel.Y * otherVel.Y <= 1e-8f)
                otherVel = _velSnapshot[j];

            var relX = other.Position.X - agent.Position.X;
            var relY = other.Position.Y - agent.Position.Y;
            var vrX = candidate.X - otherVel.X;
            var vrY = candidate.Y - otherVel.Y;
            var closing = relX * vrX + relY * vrY;   // > 0 = the pair is closing
            if (closing <= 0f)
                continue;                            // separating: overlapped pairs untangle free

            var clearance = agent.Radius + other.Radius + _parameters.ClearanceMargin;
            var vrLenSq = vrX * vrX + vrY * vrY;
            float dMin;
            if (vrLenSq <= 1e-8f)
            {
                dMin = MathF.Sqrt(relX * relX + relY * relY); // lockstep: constant distance
            }
            else
            {
                var t = MathF.Min(closing / vrLenSq, horizon);
                var px = relX - vrX * t;
                var py = relY - vrY * t;
                dMin = MathF.Sqrt(px * px + py * py);
            }

            if (dMin < clearance)
            {
                var violation = clearance - dMin;
                score += _parameters.SeparationWeight * violation * violation;
            }
        }

        return score;
    }

    // ---- spatial hash (counting sort over navgrid cells) --------------------------------

    void BuildSpatialHash()
    {
        var width = Grid.Width;
        var height = Grid.Height;
        var buckets = width * height;
        if (_bucketStart.Length != buckets + 1)
        {
            _bucketStart = new int[buckets + 1];
            if (_bucketItems.Length < _count)
                _bucketItems = new int[_count];
        }

        Array.Clear(_bucketStart);
        for (var i = 0; i < _count; i++)
            _bucketStart[BucketOf(_agents[i]) + 1]++;

        for (var b = 0; b < buckets; b++)
            _bucketStart[b + 1] += _bucketStart[b];

        PlaceItems();
    }

    int[] _cursor = [];

    void PlaceItems()
    {
        if (_cursor.Length != Grid.Width * Grid.Height)
            _cursor = new int[Grid.Width * Grid.Height];
        Array.Copy(_bucketStart, _cursor, _cursor.Length);
        for (var i = 0; i < _count; i++)
        {
            var b = BucketOf(_agents[i]);
            _bucketItems[_cursor[b]++] = i;
        }
    }

    int BucketOf(CrowdAgent agent)
    {
        var cell = Grid.WorldToCell(agent.Position);
        var cx = Math.Clamp(cell.X, 0, Grid.Width - 1);
        var cy = Math.Clamp(cell.Y, 0, Grid.Height - 1);
        return cy * Grid.Width + cx;
    }

    ReadOnlySpan<int> CollectNeighbors(int index, CrowdAgent agent, int ring)
    {
        var cell = Grid.WorldToCell(agent.Position);
        var cx = Math.Clamp(cell.X, 0, Grid.Width - 1);
        var cy = Math.Clamp(cell.Y, 0, Grid.Height - 1);
        var width = Grid.Width;
        var height = Grid.Height;
        var count = 0;

        for (var gy = cy - ring; gy <= cy + ring; gy++)
        {
            if ((uint)gy >= (uint)height)
                continue;
            for (var gx = cx - ring; gx <= cx + ring; gx++)
            {
                if ((uint)gx >= (uint)width)
                    continue;
                var b = gy * width + gx;
                for (var k = _bucketStart[b]; k < _bucketStart[b + 1]; k++)
                {
                    var j = _bucketItems[k];
                    if (j == index || !_agents[j].Enabled)
                        continue;
                    _neighbors[count++] = j;
                }
            }
        }

        // Deterministic order: insertion sort ascending by agent index.
        for (var a = 1; a < count; a++)
        {
            var value = _neighbors[a];
            var bIdx = a - 1;
            while (bIdx >= 0 && _neighbors[bIdx] > value)
            {
                _neighbors[bIdx + 1] = _neighbors[bIdx];
                bIdx--;
            }
            _neighbors[bIdx + 1] = value;
        }

        return _neighbors.AsSpan(0, count);
    }

    // ---- geometry: none needed — collision scoring is time-of-closest-approach (above) -----
}
