#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;

namespace NAudioVisualizer.Events;

/// <summary>
/// Central event bus for the application using pub-sub pattern.
/// Decouples event publishers from subscribers for better architecture.
/// Thread-safe implementation. Handlers are held strongly until their subscription is disposed,
/// so the <see cref="IDisposable"/> returned by <see cref="Subscribe{T}"/> must be kept to unsubscribe.
/// </summary>
public sealed class EventBus : IDisposable
{
    private readonly Dictionary<Type, List<IEventSubscription>> _subscriptions;
    private readonly object _lockObject = new();
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the event bus.
    /// </summary>
    public EventBus()
    {
        _subscriptions = new Dictionary<Type, List<IEventSubscription>>();
    }

    /// <summary>
    /// Subscribes to events of a specific type.
    /// </summary>
    /// <typeparam name="T">The type of event to subscribe to.</typeparam>
    /// <param name="handler">The action invoked whenever an event of type <typeparamref name="T"/> is published.</param>
    /// <returns>An <see cref="IDisposable"/> subscription that removes the handler when disposed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="handler"/> is null.</exception>
    public IDisposable Subscribe<T>(Action<T> handler) where T : class
    {
        if (handler is null)
            throw new ArgumentNullException(nameof(handler));

        lock (_lockObject)
        {
            var eventType = typeof(T);

            if (!_subscriptions.TryGetValue(eventType, out var handlers))
            {
                handlers = new List<IEventSubscription>();
                _subscriptions[eventType] = handlers;
            }

            var subscription = new EventSubscription<T>(handler, this, eventType);
            handlers.Add(subscription);

            return subscription;
        }
    }

    /// <summary>
    /// Publishes an event to all subscribers.
    /// </summary>
    /// <typeparam name="T">The type of event being published.</typeparam>
    /// <param name="eventData">The event data delivered to each subscriber.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="eventData"/> is null.</exception>
    public void Publish<T>(T eventData) where T : class
    {
        if (eventData is null)
            throw new ArgumentNullException(nameof(eventData));

        List<IEventSubscription>? handlers;

        lock (_lockObject)
        {
            if (!_subscriptions.TryGetValue(typeof(T), out var allHandlers))
                return;

            handlers = new List<IEventSubscription>(allHandlers);
        }

        // Publish outside the lock to prevent deadlocks
        foreach (var subscription in handlers)
        {
            // Skip handlers unsubscribed after the snapshot was taken
            if (!subscription.IsActive)
                continue;

            try
            {
                subscription.Invoke(eventData);
            }
            catch (Exception ex)
            {
                // Log but don't throw - allow other subscribers to process
                System.Diagnostics.Debug.WriteLine($"Error in event subscriber: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Gets the number of subscribers for a specific event type.
    /// </summary>
    /// <typeparam name="T">The type of event to inspect.</typeparam>
    /// <returns>The number of subscribers registered for events of type <typeparamref name="T"/>.</returns>
    public int GetSubscriberCount<T>() where T : class
    {
        lock (_lockObject)
        {
            return _subscriptions.TryGetValue(typeof(T), out var handlers)
                ? handlers.Count
                : 0;
        }
    }

    /// <summary>
    /// Unsubscribes all handlers for a specific event type.
    /// </summary>
    /// <typeparam name="T">The type of event whose subscribers should be removed.</typeparam>
    public void UnsubscribeAll<T>() where T : class
    {
        lock (_lockObject)
        {
            _subscriptions.Remove(typeof(T));
        }
    }

    /// <summary>
    /// Clears all subscriptions for every event type.
    /// </summary>
    public void Clear()
    {
        lock (_lockObject)
        {
            _subscriptions.Clear();
        }
    }

    /// <summary>
    /// Releases all resources used by the event bus by clearing every subscription.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        Clear();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Non-generic view of a subscription, so subscriptions for every event type can be stored together.
    /// </summary>
    private interface IEventSubscription : IDisposable
    {
        /// <summary>
        /// Gets a value indicating whether this subscription is still registered with the bus.
        /// </summary>
        /// <returns><see langword="true"/> until the subscription has been disposed; otherwise, <see langword="false"/>.</returns>
        bool IsActive { get; }

        /// <summary>
        /// Delivers the event data to the handler.
        /// </summary>
        /// <param name="eventData">An instance of the subscription's event type.</param>
        /// <exception cref="InvalidCastException">Thrown when <paramref name="eventData"/> is not of the subscription's event type.</exception>
        void Invoke(object eventData);
    }

    /// <summary>
    /// Holds a strongly typed handler for one event type until it is disposed.
    /// </summary>
    /// <typeparam name="T">The event type this subscription handles.</typeparam>
    private sealed class EventSubscription<T> : IEventSubscription where T : class
    {
        private readonly Action<T> _handler;
        private readonly EventBus _eventBus;
        private readonly Type _eventType;
        private volatile bool _active = true;

        /// <summary>
        /// Gets a value indicating whether this subscription is still registered with the bus.
        /// </summary>
        /// <returns><see langword="true"/> until the subscription has been disposed; otherwise, <see langword="false"/>.</returns>
        public bool IsActive => _active;

        /// <summary>
        /// Initializes a new instance of the <see cref="EventSubscription{T}"/> class.
        /// </summary>
        /// <param name="handler">The handler to hold strongly until this subscription is disposed.</param>
        /// <param name="eventBus">The event bus that owns this subscription.</param>
        /// <param name="eventType">The type of event this subscription handles.</param>
        public EventSubscription(Action<T> handler, EventBus eventBus, Type eventType)
        {
            _handler = handler;
            _eventBus = eventBus;
            _eventType = eventType;
        }

        /// <summary>
        /// Delivers the event data to the handler.
        /// </summary>
        /// <param name="eventData">An instance of <typeparamref name="T"/>.</param>
        public void Invoke(object eventData) => _handler((T)eventData);

        /// <summary>
        /// Unsubscribes this subscription from the owning event bus.
        /// </summary>
        public void Dispose()
        {
            _active = false;
            _eventBus.Unsubscribe(this, _eventType);
        }
    }

    /// <summary>
    /// Removes a specific subscription from the bus.
    /// </summary>
    private void Unsubscribe(IEventSubscription subscription, Type eventType)
    {
        lock (_lockObject)
        {
            if (_subscriptions.TryGetValue(eventType, out var handlers))
            {
                handlers.Remove(subscription);
            }
        }
    }
}
