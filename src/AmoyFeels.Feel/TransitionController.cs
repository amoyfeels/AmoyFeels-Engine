using AmoyFeels.Render;
using AmoyFeels.Tween;
using AmoyFeels.Numerics;

namespace AmoyFeels.Feel;

/// <summary>
/// Scene-transition kinds (v1 set): <see cref="Fade"/> is the workhorse; the wipes and the
/// slide cover from one direction. Names describe the motion of the covering boundary:
/// <see cref="WipeLeft"/> travels LEFTWARD (enters at the right edge), <see cref="WipeRight"/>
/// travels rightward (enters at the left edge).
/// </summary>
public enum TransitionKind
{
    /// <summary>Cross-fade: the screen darkens (to <see cref="TransitionController.CoverColor"/>) and lightens.</summary>
    Fade,

    /// <summary>Boundary travels leftward: the cover enters at the RIGHT edge with a soft two-quad edge.</summary>
    WipeLeft,

    /// <summary>Boundary travels rightward: the cover enters at the LEFT edge with a soft two-quad edge.</summary>
    WipeRight,

    /// <summary>Whole overlay slab slides up from below the bottom edge (v1: the reveal slides back down — the exact time-mirror of the cover).</summary>
    SlideUp,
}

/// <summary>
/// Scene-transition overlay: a two-phase cover → reveal animation with an optional
/// <c>onMidpoint</c> action that fires exactly once, at full cover — the intended place
/// to perform the actual scene switch so no player ever sees a hard cut.
///
/// <para><b>Phases:</b> cover 0→1 over <see cref="DurationSeconds"/>, then reveal 1→0 over
/// the same duration (the exact time-mirror of the cover). Easing via
/// <see cref="Ease.Evaluate"/> (default <see cref="EaseKind.InOutSine"/>). Deterministic
/// given the same deltas — no wall clock, no randomness.</para>
///
/// <para><b>Exact look (v1):</b> <see cref="TransitionKind.Fade"/> = one full-screen quad whose
/// alpha rises to <see cref="CoverColor"/>'s. Wipes = a solid rect covering
/// <c>coverage × width</c> from the entry edge, plus a soft trailing edge of TWO thin bands
/// (each 2% of the view width, minimum 1 world unit) past the boundary at 55% and 25% of the
/// cover alpha. <see cref="TransitionKind.SlideUp"/> = one full-screen slab whose top edge
/// sits at <c>viewBottom + coverage × height</c> (it hangs below, off-screen, when clear).
/// Everything draws on its own sprite pass at layer <c>int.MaxValue</c>, above all game art.</para>
///
/// <para><b>Clock-agnostic:</b> <see cref="Update"/> takes a plain delta — pass the ui clock's
/// delta so transitions finish even while gameplay is paused.</para>
///
/// <para>Zero per-frame allocations. AOT-safe (no reflection). Stated package reference
/// exception: AmoyFeels.Feel → AmoyFeels.Tween (easing) — see the csproj.</para>
/// </summary>
public sealed class TransitionController
{
    /// <summary>Cover alpha falls to 55% then 25% across the two soft-edge bands (wipes).</summary>
    const float BandAlpha1 = 0.55f;

    /// <inheritdoc cref="BandAlpha1"/>
    const float BandAlpha2 = 0.25f;

    readonly float _duration;
    readonly EaseKind _ease;

    TransitionKind _kind = TransitionKind.Fade;
    Action? _onMidpoint;
    float _elapsed;
    bool _running;
    bool _parked;
    bool _midpointFired;

    /// <summary>Seconds for one phase (cover OR reveal). Total animation is twice this.</summary>
    public float DurationSeconds => _duration;

    /// <summary>Total cover+reveal duration in seconds (2 × <see cref="DurationSeconds"/>).</summary>
    public float TotalSeconds => _duration * 2f;

    /// <summary>Easing curve applied to both phases (ctor parameter <c>ease</c>).</summary>
    public EaseKind Easing => _ease;

    /// <summary>Cover colour (RGB + alpha). Default: opaque black.</summary>
    public float4 CoverColor = new(0f, 0f, 0f, 1f);

    /// <summary>
    /// The texture the overlay quads sample (a plain white texture gives a solid colour).
    /// MUST be set before <see cref="Draw"/>: texture creation is only legal outside the
    /// renderer frame, and <see cref="Draw"/> runs inside one — the demo assigns its white
    /// texture at startup.
    /// </summary>
    public Texture2D? OverlayTexture { get; set; }

    /// <summary>True while a transition is animating, or while parked covered (see <see cref="SnapCovered"/>).</summary>
    public bool IsRunning => _running || _parked;

    /// <summary>
    /// True while the screen is fully covered around the midpoint (the window where
    /// <c>onMidpoint</c> fired — do the scene switch there). With eased curves the value
    /// lingers a tick or two after the midpoint as coverage decays from 1.
    /// </summary>
    public bool IsCovering => _parked || (_running && _midpointFired && Coverage01() >= 0.999f);

    /// <summary>
    /// Progress through the whole animation: 0 = untouched/cleared, 1 = finished or
    /// parked covered. Monotonic per run.
    /// </summary>
    public float Progress01 => _elapsed <= 0f ? 0f : _elapsed >= TotalSeconds ? 1f : _elapsed / TotalSeconds;

    public TransitionController(float durationSeconds = 0.35f, EaseKind ease = EaseKind.InOutSine)
    {
        if (durationSeconds <= 0f)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), durationSeconds, "Transition duration must be positive.");
        _duration = durationSeconds;
        _ease = ease;
    }

    /// <summary>
    /// Starts a transition, REPLACING any transition already running (its midpoint action is
    /// discarded un-fired). <paramref name="onMidpoint"/> fires exactly once when the screen
    /// becomes fully covered — the right place for the scene switch.
    /// </summary>
    public void Start(TransitionKind kind, Action? onMidpoint)
    {
        _kind = kind;
        _onMidpoint = onMidpoint;
        _elapsed = 0f;
        _running = true;
        _parked = false;
        _midpointFired = false;
    }

    /// <summary>
    /// Advances the transition by <paramref name="delta"/> seconds (any clock; values ≤ 0 are
    /// ignored). The midpoint fires at the end of the cover phase; the run ends at
    /// <see cref="TotalSeconds"/>.
    /// </summary>
    public void Update(float delta)
    {
        if (!_running || _parked)
            return;

        if (delta > 0f)
            _elapsed += delta;

        if (!_midpointFired && _elapsed >= _duration)
        {
            _midpointFired = true;
            _onMidpoint?.Invoke();
        }

        if (_elapsed >= TotalSeconds)
        {
            _elapsed = TotalSeconds;
            _running = false;
        }
    }

    /// <summary>
    /// Draws the overlay in its own sprite pass over the camera's visible area (slightly
    /// over-sized by 1% so pixel-perfect snapping can never leave a hairline gap).
    /// No-op when nothing is showing. See the class remarks for the exact per-kind look.
    /// </summary>
    public void Draw(Renderer renderer, OrthoCamera2D camera)
    {
        var coverage = Coverage01();
        if ((!_running && !_parked) || coverage <= 0f)
            return;

        if (OverlayTexture is not { } texture)
            throw new InvalidOperationException(
                "TransitionController.OverlayTexture must be set before Draw (texture creation is not allowed inside the renderer frame).");

        // Visible world area = ViewSize / Zoom centred on Position (mirrors the batcher's
        // pixel-perfect zoom rounding); expanded 1% per side to cover snapping edges.
        var zoom = camera.PixelPerfect ? MathF.Max(1f, MathF.Round(camera.Zoom)) : camera.Zoom;
        if (zoom <= 0f)
            zoom = 1f;
        var width = camera.ViewSize.X / zoom;
        var height = camera.ViewSize.Y / zoom;
        var marginX = width * 0.01f;
        var marginY = height * 0.01f;
        var left = camera.Position.X - width * 0.5f - marginX;
        var top = camera.Position.Y + height * 0.5f + marginY;
        var fullW = width + marginX * 2f;
        var fullH = height + marginY * 2f;

        renderer.Begin2D(camera);
        switch (_kind)
        {
            case TransitionKind.Fade:
                Solid(renderer, texture, left, top, fullW, fullH, coverage);
                break;

            case TransitionKind.WipeLeft:
            {
                // Boundary travels leftward: cover enters at the RIGHT edge.
                var boundary = left + (1f - coverage) * fullW;
                Solid(renderer, texture, boundary, top, left + fullW - boundary, fullH, 1f);
                SoftEdge(renderer, texture, boundary, top, fullH, bandLeft: boundary - BandWidth(fullW), -1f);
                break;
            }

            case TransitionKind.WipeRight:
            {
                // Boundary travels rightward: cover enters at the LEFT edge.
                var boundary = left + coverage * fullW;
                Solid(renderer, texture, left, top, boundary - left, fullH, 1f);
                SoftEdge(renderer, texture, boundary, top, fullH, bandLeft: boundary, +1f);
                break;
            }

            case TransitionKind.SlideUp:
            {
                // Slab hangs below its top edge (Origin (0.5, 0)); top edge rises with coverage.
                var topEdge = top - fullH + coverage * fullH;
                renderer.DrawSprite(texture, new Sprite2D
                {
                    Position = new float2(left + fullW * 0.5f, topEdge),
                    Size = new float2(fullW, fullH),
                    Origin = new float2(0.5f, 0f),
                    Color = new float4(CoverColor.X, CoverColor.Y, CoverColor.Z, CoverColor.W),
                    Layer = int.MaxValue,
                });
                break;
            }
        }

        renderer.End2D();
    }

    /// <summary>
    /// Jumps to fully covered WITHOUT animating and WITHOUT firing a midpoint — for save-load
    /// jumps and scene resets that must skip the animation: <see cref="SnapCovered"/>, do the
    /// work, <see cref="SnapClear"/>. Overrides (and discards) any running transition.
    /// </summary>
    public void SnapCovered()
    {
        _parked = true;
        _running = false;
        _elapsed = TotalSeconds;
        _midpointFired = false;
        _onMidpoint = null;
    }

    /// <summary>Ends everything (running or parked) and clears the screen. Idempotent.</summary>
    public void SnapClear()
    {
        _parked = false;
        _running = false;
        _elapsed = 0f;
        _midpointFired = false;
        _onMidpoint = null;
    }

    /// <summary>
    /// Pure test seam: the coverage maths for one kind. <paramref name="phase01"/> is the
    /// eased coverage parameter: 0 = clear, 1 = fully covered (callers pass
    /// <c>1 − eased(revealT)</c> for the reveal phase, which is the exact time-mirror).
    /// Returns (coverAmount, edgePosition) where <c>coverAmount</c> is how much of the screen
    /// is covered (0..1 — the fade's alpha multiplier) and <c>edgePosition</c> is the covering
    /// boundary measured from the LEFT edge of the screen as a fraction of screen width
    /// (for <see cref="TransitionKind.SlideUp"/> it is the slab's top edge from the bottom,
    /// as a fraction of screen height).
    /// </summary>
    public static (float CoverAmount, float EdgePosition) ComputeCoverage(TransitionKind kind, float phase01)
    {
        var p = phase01 <= 0f ? 0f : phase01 >= 1f ? 1f : phase01;
        return kind switch
        {
            TransitionKind.WipeLeft => (p, 1f - p),
            TransitionKind.WipeRight => (p, p),
            TransitionKind.SlideUp => (p, p),
            _ => (p, p),
        };
    }

    /// <summary>The eased coverage parameter for the current state (0 clear … 1 covered).</summary>
    float Coverage01()
    {
        if (_parked)
            return 1f;
        if (!_running)
            return 0f;
        if (_elapsed <= _duration)
            return Tween.Ease.Evaluate(_ease, _elapsed / _duration);

        var revealT = (_elapsed - _duration) / _duration;
        return 1f - Tween.Ease.Evaluate(_ease, revealT >= 1f ? 1f : revealT);
    }

    static float BandWidth(float fullWidth) => MathF.Max(1f, fullWidth * 0.02f);

    void Solid(Renderer renderer, Texture2D texture, float x, float top, float w, float h, float alphaScale)
    {
        if (w <= 0f || h <= 0f || alphaScale <= 0f)
            return;
        renderer.DrawSprite(texture, new Sprite2D
        {
            Position = new float2(x, top),
            Size = new float2(w, h),
            Origin = new float2(0f, 0f),
            Color = new float4(CoverColor.X, CoverColor.Y, CoverColor.Z, CoverColor.W * alphaScale),
            Layer = int.MaxValue,
        });
    }

    /// <summary>Two trailing bands past the wipe boundary: <paramref name="bandLeft"/> plus
    /// <paramref name="direction"/> × 2 band widths, at 55% / 25% cover alpha. Skipped at full cover.</summary>
    void SoftEdge(Renderer renderer, Texture2D texture, float boundary, float top, float h, float bandLeft, float direction)
    {
        if (Coverage01() >= 1f)
            return;
        var bw = BandWidth(boundary);
        var alpha = Coverage01();
        Solid(renderer, texture, bandLeft, top, bw, h, BandAlpha1 * alpha);
        Solid(renderer, texture, bandLeft + direction * bw, top, bw, h, BandAlpha2 * alpha);
    }
}
