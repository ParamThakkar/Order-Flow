namespace OrderFlow.SharedKernel;

public abstract class AggregateRoot<TId> : Entity<TId>
    where TId : notnull
{
    private readonly List<IDomainEvent> _events = [];

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _events.AsReadOnly();

    protected void RaiseDomainEvent(IDomainEvent domainEvent) => _events.Add(domainEvent);

    protected void ClearDomainEvents() => _events.Clear();
}
