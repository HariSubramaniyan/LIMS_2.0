using Registration.Application;
using Registration.Domain;

namespace Registration.Api;

// Fail-closed stand-ins for adapters that later steps implement. They never fabricate data:
// every call fails, so no registration can appear to succeed before the real adapters exist.

public sealed class UnimplementedEventPublisher : IEventPublisher
{
    public Task PublishAsync(RegistrationCompleted evt, CancellationToken ct) =>
        throw new NotSupportedException("Event publishing is not implemented; the broker is undecided.");
}
