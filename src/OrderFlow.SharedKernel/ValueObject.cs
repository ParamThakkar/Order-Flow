using System;

namespace OrderFlow.SharedKernel;

public abstract class ValueObject : IEquatable<ValueObject>
{
    protected abstract IEnumerable<object> GetEqualityComponents();

    public override bool Equals(object? obj) =>
        obj is ValueObject other && Equals(other);

    public override int GetHashCode() =>
        GetEqualityComponents()
        .Aggregate(0, (hash, component) =>
                        HashCode.Combine(hash, component));

    public bool Equals(ValueObject? other) =>
        other is not null &&
        GetEqualityComponents().SequenceEqual(other.GetEqualityComponents())
;
}
