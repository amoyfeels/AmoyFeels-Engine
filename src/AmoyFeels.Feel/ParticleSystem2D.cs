using AmoyFeels.Render;
using AmoyFeels.Numerics;

namespace AmoyFeels.Feel;

/// <summary>A burst description for <see cref="ParticleSystem2D.Emit"/>. Ranges are sampled per particle.</summary>
public struct ParticleConfig
{
    /// <summary>Spawn position (world, Y-up).</summary>
    public float2 Position;

    /// <summary>Minimum initial velocity (world units/second).</summary>
    public float2 VelocityMin;

    /// <summary>Maximum initial velocity (world units/second).</summary>
    public float2 VelocityMax;

    /// <summary>Minimum lifetime in seconds.</summary>
    public float LifeSecondsMin;

    /// <summary>Maximum lifetime in seconds.</summary>
    public float LifeSecondsMax;

    /// <summary>Size at birth (world units).</summary>
    public float2 SizeStart;

    /// <summary>Size at death (world units); interpolated over the lifetime.</summary>
    public float2 SizeEnd;

    /// <summary>Colour at birth.</summary>
    public float4 ColorStart;

    /// <summary>Colour at death; interpolated over the lifetime.</summary>
    public float4 ColorEnd;

    /// <summary>Constant vertical acceleration (world units/second²). 0 = no gravity.</summary>
    public float GravityY;

    /// <summary>Minimum spin (radians/second).</summary>
    public float RotationSpeedMin;

    /// <summary>Maximum spin (radians/second).</summary>
    public float RotationSpeedMax;
}

/// <summary>A read-only view of one pool slot — the test/introspection seam.</summary>
public struct ParticleState
{
    /// <summary>Current world position.</summary>
    public float2 Position;

    /// <summary>Current interpolated size.</summary>
    public float2 Size;

    /// <summary>Current interpolated colour.</summary>
    public float4 Color;

    /// <summary>Current rotation (radians).</summary>
    public float Rotation;

    /// <summary>Seconds since emission.</summary>
    public float Age;

    /// <summary>Total lifetime in seconds.</summary>
    public float LifeSeconds;

    /// <summary>False when the slot is free (not drawing).</summary>
    public bool Alive;
}

/// <summary>
/// A pooled 2D particle system for sparks, dust, smoke and other game-feel garnish.
///
/// The pool is preallocated at construction — after warmup nothing allocates per frame:
/// emission reuses free slots from a stack, and alive particles form an intrusive linked
/// list in exact emission order (oldest first), so <see cref="Draw"/> renders them in the
/// order they spawned (no y-sorting — pass layers to control sorting).
///
/// Motion is semi-implicit (symplectic) Euler per particle: velocity.Y += GravityY·dt first,
/// then position += velocity·dt (stable under gravity), rotation += spin·dt, and size/colour
/// lerp across the lifetime. Particles die on
/// lifetime expiry only. All time comes from the caller's delta (clock-agnostic).
/// </summary>
public sealed class ParticleSystem2D
{
    private readonly int _capacity;
    private readonly float2[] _position;
    private readonly float2[] _velocity;
    private readonly float2[] _sizeStart;
    private readonly float2[] _sizeEnd;
    private readonly float4[] _colorStart;
    private readonly float4[] _colorEnd;
    private readonly float[] _rotation;
    private readonly float[] _rotationSpeed;
    private readonly float[] _gravityY;
    private readonly float[] _age;
    private readonly float[] _life;
    private readonly int[] _prev;
    private readonly int[] _next;
    private readonly int[] _free;
    private readonly Random _rng = new(1234); // one allocation at construction; seeds burst variation

    private int _freeCount;
    private int _head = -1;
    private int _tail = -1;

    /// <summary>Creates a pool with a fixed slot count (particles are recycled, never resized).</summary>
    /// <exception cref="ArgumentOutOfRangeException">capacity is not positive.</exception>
    public ParticleSystem2D(int capacity = 1024)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Capacity must be positive.");

        _capacity = capacity;
        _position = new float2[capacity];
        _velocity = new float2[capacity];
        _sizeStart = new float2[capacity];
        _sizeEnd = new float2[capacity];
        _colorStart = new float4[capacity];
        _colorEnd = new float4[capacity];
        _rotation = new float[capacity];
        _rotationSpeed = new float[capacity];
        _gravityY = new float[capacity];
        _age = new float[capacity];
        _life = new float[capacity];
        _prev = new int[capacity];
        _next = new int[capacity];
        _free = new int[capacity];

        for (var i = 0; i < capacity; i++)
            _free[i] = capacity - 1 - i;
        _freeCount = capacity;
    }

    /// <summary>Number of live particles.</summary>
    public int AliveCount => _capacity - _freeCount;

    /// <summary>Fixed pool size.</summary>
    public int Capacity => _capacity;

    /// <summary>
    /// Emits up to <paramref name="count"/> particles (velocity/life/spin are sampled
    /// uniformly from the config's ranges). Returns how many actually spawned — less than
    /// <paramref name="count"/> when the pool fills up.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">count is negative.</exception>
    public int Emit(in ParticleConfig config, int count = 1)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Count must be >= 0.");

        var spawned = 0;
        for (var i = 0; i < count && _freeCount > 0; i++)
        {
            var slot = _free[--_freeCount];
            _position[slot] = config.Position;
            _velocity[slot] = new float2(
                Lerp(config.VelocityMin.X, config.VelocityMax.X, (float)_rng.NextDouble()),
                Lerp(config.VelocityMin.Y, config.VelocityMax.Y, (float)_rng.NextDouble()));
            _sizeStart[slot] = config.SizeStart;
            _sizeEnd[slot] = config.SizeEnd;
            _colorStart[slot] = config.ColorStart;
            _colorEnd[slot] = config.ColorEnd;
            _gravityY[slot] = config.GravityY;
            _rotation[slot] = 0f;
            _rotationSpeed[slot] = Lerp(
                config.RotationSpeedMin, config.RotationSpeedMax, (float)_rng.NextDouble());
            _age[slot] = 0f;
            _life[slot] = MathF.Max(1e-3f, Lerp(
                config.LifeSecondsMin, config.LifeSecondsMax, (float)_rng.NextDouble()));

            LinkAtTail(slot);
            spawned++;
        }

        return spawned;
    }

    /// <summary>
    /// Ages all particles by <paramref name="delta"/> seconds: Euler integration of
    /// velocity and per-particle gravity, spin, lifetime expiry (the only death cause).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">delta is negative.</exception>
    public void Update(float delta)
    {
        if (delta < 0)
            throw new ArgumentOutOfRangeException(nameof(delta), delta, "Delta must be >= 0.");

        var slot = _head;
        while (slot >= 0)
        {
            var next = _next[slot];
            _age[slot] += delta;
            if (_age[slot] >= _life[slot])
            {
                Unlink(slot);
                _free[_freeCount++] = slot;
                slot = next;
                continue;
            }

            _velocity[slot].Y += _gravityY[slot] * delta;
            _position[slot] = new float2(
                _position[slot].X + _velocity[slot].X * delta,
                _position[slot].Y + _velocity[slot].Y * delta);
            _rotation[slot] += _rotationSpeed[slot] * delta;
            slot = next;
        }
    }

    /// <summary>
    /// Draws every live particle (emission order: oldest first) as one sprite each.
    /// Call inside Begin2D…End2D. Size and colour are interpolated at draw time.
    /// </summary>
    public void Draw(Renderer renderer, Texture2D texture, int drawLayer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(texture);

        for (var slot = _head; slot >= 0; slot = _next[slot])
        {
            var t = _age[slot] / _life[slot];
            renderer.DrawSprite(texture, new Sprite2D
            {
                Position = _position[slot],
                Size = Lerp(_sizeStart[slot], _sizeEnd[slot], t),
                Color = Lerp(_colorStart[slot], _colorEnd[slot], t),
                Rotation = _rotation[slot],
                Origin = new float2(0.5f, 0.5f),
                Layer = drawLayer,
            });
        }
    }

    /// <summary>Reads one pool slot (any index 0..Capacity−1). False when out of range.</summary>
    public bool TryGetParticle(int slot, out ParticleState state)
    {
        if (slot < 0 || slot >= _capacity)
        {
            state = default;
            return false;
        }

        var alive = _age[slot] < _life[slot] && IsLinked(slot);
        var t = _life[slot] > 0 ? MathF.Min(1f, _age[slot] / _life[slot]) : 1f;
        state = new ParticleState
        {
            Position = _position[slot],
            Size = Lerp(_sizeStart[slot], _sizeEnd[slot], t),
            Color = Lerp(_colorStart[slot], _colorEnd[slot], t),
            Rotation = _rotation[slot],
            Age = _age[slot],
            LifeSeconds = _life[slot],
            Alive = alive,
        };
        return true;
    }

    /// <summary>
    /// Walks live particles in emission order (oldest first): pass −1 for the first slot,
    /// then each returned slot for the next; the walk ends with a negative result.
    /// </summary>
    public int NextAliveSlot(int slot) => slot < 0 ? _head : _next[slot];

    /// <summary>Kills every particle and resets the pool.</summary>
    public void Clear()
    {
        for (var i = 0; i < _capacity; i++)
        {
            _free[i] = _capacity - 1 - i;
            _prev[i] = 0;
            _next[i] = 0;
            _age[i] = 0f;
            _life[i] = 0f;
        }

        _freeCount = _capacity;
        _head = -1;
        _tail = -1;
    }

    private void LinkAtTail(int slot)
    {
        _prev[slot] = _tail;
        _next[slot] = -1;
        if (_tail >= 0)
            _next[_tail] = slot;
        else
            _head = slot;
        _tail = slot;
    }

    private void Unlink(int slot)
    {
        if (_prev[slot] >= 0)
            _next[_prev[slot]] = _next[slot];
        else
            _head = _next[slot];

        if (_next[slot] >= 0)
            _prev[_next[slot]] = _prev[slot];
        else
            _tail = _prev[slot];

        _prev[slot] = -1;
        _next[slot] = -1;
    }

    private bool IsLinked(int slot) =>
        _head == slot || _prev[slot] >= 0 || _next[slot] >= 0 || _tail == slot;

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float2 Lerp(float2 a, float2 b, float t) =>
        new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    private static float4 Lerp(float4 a, float4 b, float t) =>
        new(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            a.Z + (b.Z - a.Z) * t,
            a.W + (b.W - a.W) * t);
}
