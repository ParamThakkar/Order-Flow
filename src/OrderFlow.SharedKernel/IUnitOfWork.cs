using System;

namespace OrderFlow.SharedKernel;

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct = default);
}
