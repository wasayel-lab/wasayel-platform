namespace ACommerce.Templates.Customer.Marketplace.Services.Events;

public interface IDomainEventOutbox
{
    ValueTask PublishAsync<T>(T domainEvent, CancellationToken ct = default)
        where T : class, IDomainEvent;
}
