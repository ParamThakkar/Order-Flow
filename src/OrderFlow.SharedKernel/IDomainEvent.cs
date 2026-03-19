using MediatR;

namespace OrderFlow.SharedKernel;

public interface IDomainEvent : INotification
{
    public Guid EventId { get; set; }
    public DateTime OccuredOnUtc { get; set; }
}
