namespace OrderFlow.SharedKernel;

public abstract class Entity<TId> : IEquatable<Entity<TId>>
    where TId : notnull
{
    public TId Id { get; protected init; } = default!;

    public override int GetHashCode() => Id.GetHashCode();
    public override bool Equals(object? obj) => obj is not null
        && obj is Entity<TId> other
        && Equals(other);
    public bool Equals(Entity<TId>? other) => other is not null && Id.Equals(other.Id);

    public static bool operator ==(Entity<TId>? left, Entity<TId>? right) => Equals(left, right);
    public static bool operator !=(Entity<TId>? left, Entity<TId>? right) => !Equals(left, right);
}
