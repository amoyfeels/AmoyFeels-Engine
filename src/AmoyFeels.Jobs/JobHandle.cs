namespace AmoyFeels.Jobs;

/// <summary>Opaque reference to a scheduled job. The default value is invalid.</summary>
/// <remarks>
/// A handle identifies one call to <see cref="JobSystem.Schedule"/> or
/// <see cref="JobSystem.ScheduleFor"/> — a whole range counts as ONE job. Handles stay valid
/// for the lifetime of the <see cref="JobSystem"/> that issued them (v1 keeps job records
/// until disposal; see the class remarks on <see cref="JobSystem"/>).
/// </remarks>
public struct JobHandle : IEquatable<JobHandle>
{
    /// <summary>Stable job identifier. 0 = invalid (the default value).</summary>
    public long Id;

    /// <summary>Creates a handle for a job identifier (issued by <see cref="JobSystem"/>).</summary>
    public JobHandle(long id) => Id = id;

    /// <summary>True when the handle refers to a real job.</summary>
    public readonly bool IsValid => Id != 0;

    /// <summary>True when both handles refer to the same job.</summary>
    public readonly bool Equals(JobHandle other) => Id == other.Id;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is JobHandle other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => Id.GetHashCode();

    /// <summary>True when both handles refer to the same job.</summary>
    public static bool operator ==(JobHandle left, JobHandle right) => left.Equals(right);

    /// <summary>True when the handles refer to different jobs.</summary>
    public static bool operator !=(JobHandle left, JobHandle right) => !left.Equals(right);

    /// <inheritdoc />
    public override readonly string ToString() => IsValid ? $"JobHandle({Id})" : "JobHandle(invalid)";
}
