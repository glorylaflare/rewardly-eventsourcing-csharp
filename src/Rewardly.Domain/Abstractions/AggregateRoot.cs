using Rewardly.Domain.DomainEvents.v1;
using Rewardly.Domain.Interfaces.v1;

namespace Rewardly.Domain.Abstractions;

public abstract class AggregateRoot : IAggregateRoot
{
    private readonly List<IEvent> _uncommittedEvents = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Dictionary<Type, MethodInfo>> _applyMethodsCache = new();

    public Guid Id { get; protected set; }
    public int Version { get; private set; }

    public IReadOnlyCollection<IEvent> GetUncommittedEvents()
        => _uncommittedEvents.AsReadOnly();

    public void ClearUncommittedEvents()
        => _uncommittedEvents.Clear();

    protected void RaiseEvent(IEvent @event)
    {
        if (@event is DomainEvent domainEvent)
            domainEvent.SetVersion(Version + 1);

        ApplyEvent(@event);
        _uncommittedEvents.Add(@event);
        Version = @event.Version;
    }

    public void LoadFromHistory(IEnumerable<IEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        if (_uncommittedEvents.Count > 0)
            throw new InvalidOperationException("Cannot load history when uncommitted events exist.");

        foreach (IEvent @event in events)
        {
            int expectedVersion = Version + 1;

            if (@event.Version != expectedVersion)
                throw new InvalidOperationException($"Invalid event sequence. Expected version {expectedVersion}, but received {@event.Version}.");
            
            if (Version > 0 && @event.AggregateId != Id)
                throw new InvalidOperationException($"Event belongs to another aggregate. Expected {Id}, but received {@event.AggregateId}.");
            
            ApplyEvent(@event);
            Version = @event.Version;
        }
    }

    private void ApplyEvent(IEvent @event)
    {
        Type? aggregateType = GetType();

        if (!_applyMethodsCache.TryGetValue(aggregateType, out Dictionary<Type, MethodInfo>? methods))
        {
            methods = aggregateType
                .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                .Where(m => m.Name == "Apply" && m.GetParameters().Length == 1)
                .ToDictionary(
                    m => m.GetParameters()[0].ParameterType,
                    m => m
                );
            
            _applyMethodsCache[aggregateType] = methods;
        }

        if (!methods.TryGetValue(@event.GetType(), out MethodInfo? method))
            throw new InvalidOperationException($"No Apply method found for event type '{@event.GetType().Name}' in aggregate '{@aggregateType.Name}'.");

        method.Invoke(this, new object[] { @event });
    }

    protected void RestoreVersion(int version)
    {
        if (version < 0)
            throw new ArgumentOutOfRangeException(nameof(version));

        Version = version;
    }
}
