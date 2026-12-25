using System;

namespace CatModManager.PluginSdk;

[ImplementedBy(ImplementedBy.Cmm)]
public interface IEventBus
{
    void Publish<T>(T eventData);
    void Subscribe<T>(Action<T> handler);
    void Unsubscribe<T>(Action<T> handler);
}

