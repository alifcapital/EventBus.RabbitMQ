using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using EventBus.RabbitMQ.Instrumentation;
using EventBus.RabbitMQ.Instrumentation.Trace;
using EventBus.RabbitMQ.Publishers.Models;
using EventStorage.Instrumentation;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using InMemoryMessaging.Extensions;

namespace EventBus.RabbitMQ.Publishers.Managers;

/// <summary>
/// The implementation of <see cref="IEventPublisherManager"/> to use when outbox is not enabled.
/// </summary>
internal class EventPublisherManager(
    ILogger<EventPublisherManager> logger,
    IEventPublisherCollector eventPublisherCollector = null,
    IHostApplicationLifetime applicationLifetime = null
) : IEventPublisherManager
{
    private readonly ConcurrentDictionary<Guid, IPublishEvent> _eventsToPublish = [];

    /// <summary>
    /// While the application is stopping, the errors are caused by the shutdown, so there is no need to report them.
    /// The exception is still thrown to let the caller know that the event is not published.
    /// </summary>
    private bool IsApplicationStopping => applicationLifetime?.ApplicationStopping.IsCancellationRequested == true;

    #region PublishAsync

    public async Task PublishAsync<TPublishEvent>(TPublishEvent publishEvent, CancellationToken cancellationToken)
        where TPublishEvent : class, IPublishEvent
    {
        await PublishEventToRabbitMqAsync(publishEvent, cancellationToken);
    }

    #endregion

    #region Collect

    public void Collect<TPublishEvent>(TPublishEvent publishEvent) where TPublishEvent : class, IPublishEvent
    {
        if (!_eventsToPublish.ContainsKey(publishEvent.EventId))
            _eventsToPublish.TryAdd(publishEvent.EventId, publishEvent);
    }

    #endregion

    #region CleanCollectedEvents

    public virtual void CleanCollectedEvents()
    {
        _eventsToPublish.Clear();
    }

    #endregion

    #region PublishCollectedEvents

    /// <summary>
    /// Publish all collected events to the RabbitMQ.
    /// </summary>
    private async Task PublishCollectedEventsAsync()
    {
        foreach (var eventToPublish in _eventsToPublish.Values)
            await PublishEventToRabbitMqAsync(eventToPublish, CancellationToken.None);

        CleanCollectedEvents();
    }

    #endregion

    #region PublishEventToRabbitMq

    /// <summary>
    /// Publish an event to the RabbitMQ. If the RabbitMQ is not enabled, it will log a warning and return.
    /// </summary>
    private async Task PublishEventToRabbitMqAsync<TPublishEvent>(TPublishEvent publishEvent,
        CancellationToken cancellationToken)
        where TPublishEvent : class, IPublishEvent
    {
        if (eventPublisherCollector == null)
        {
            logger.LogWarning(
                "There is an event ready to be published through the message broker, but RabbitMQ is not enabled.");
            return;
        }

        var publisherType = publishEvent.GetType();
        var eventTypeName = publisherType.Name;
        Activity activity = null;
        byte[] messageBody = null;
        try
        {
            var eventSettings = eventPublisherCollector.GetPublisherSettings(publishEvent);
            eventTypeName = eventSettings.EventTypeName;

            logger.LogDebug("MQ: Publishing event '{EventName}' (ID: {EventId})", eventTypeName, publishEvent.EventId);

            var traceParentId = Activity.Current?.Id;
            activity = EventBusTraceInstrumentation.StartActivity(
                $"MQ: Publishing event '{eventTypeName}' (ID: {publishEvent.EventId})", ActivityKind.Producer,
                traceParentId);

            await using var channel =
                await eventPublisherCollector.CreateRabbitMqChannelAsync(eventSettings, cancellationToken);

            var properties = new BasicProperties
            {
                MessageId = publishEvent.EventId.ToString(),
                Type = eventTypeName,
                DeliveryMode = DeliveryModes.Persistent
            };

            var headers = new Dictionary<string, object>
            {
                {
                    EventStorageInvestigationTagNames.EventNamingPolicyTypeTag,
                    eventSettings.PropertyNamingPolicy?.ToString()
                }
            };
            if (activity is not null)
                headers.Add(EventBusTraceInstrumentation.TraceParentIdKey, activity.Id);

            if (publishEvent.Headers?.Count > 0)
            {
                foreach (var item in publishEvent.Headers)
                    headers.Add(item.Key, item.Value);
            }

            var jsonSerializerSetting = eventSettings.GetJsonSerializer();
            messageBody = JsonSerializer.SerializeToUtf8Bytes(publishEvent, publisherType, jsonSerializerSetting);

            if (activity is not null)
            {
                if (EventBusTraceInstrumentation.ShouldAttachEventPayload)
                {
                    var payload = Encoding.UTF8.GetString(messageBody);
                    activity.AddEvent(EventBusInvestigationTagNames.EventPayloadTag, payload);
                }

                if (EventBusTraceInstrumentation.ShouldAttachEventHeaders)
                {
                    var headersAsJson = JsonSerializer.Serialize(headers);
                    activity.AddEvent(EventBusInvestigationTagNames.EventHeadersTag, headersAsJson);
                }
            }

            properties.Headers = headers;
            await channel.BasicPublishAsync(
                exchange: eventSettings.VirtualHostSettings.ExchangeName,
                routingKey: eventSettings.RoutingKey,
                mandatory: false,
                basicProperties: properties,
                body: messageBody,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !IsApplicationStopping)
        {
            EventBusTraceInstrumentation.AttachErrorWithEventData(activity, ex, () => messageBody is not null
                ? Encoding.UTF8.GetString(messageBody)
                // The error occurred before serializing the event with the configured settings.
                : JsonSerializer.Serialize(publishEvent, publisherType));
            logger.LogError(ex, "Error while publishing RabbitMQ event '{EventName}'.", eventTypeName);
            throw;
        }
        finally
        {
            activity?.Dispose();
        }
    }

    #endregion

    #region Dispose

    private bool _disposed;

    /// <summary>
    /// Publishes the collected events. The DI container calls it when an async scope ends, like an ASP.NET Core request.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await DisposingAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Publishes the collected events, blocking the thread until they are published.
    /// The DI container calls it when a sync scope ends; prefer <see cref="DisposeAsync"/>.
    /// </summary>
    public void Dispose()
    {
        Disposing();
        GC.SuppressFinalize(this);
    }

    private void Disposing()
    {
        DisposingAsync().GetAwaiter().GetResult();
    }

    /// <summary>
    /// Publish all collected events to the RabbitMQ before disposing the object.
    /// </summary>
    private async Task DisposingAsync()
    {
        if (_disposed) return;

        await PublishCollectedEventsAsync();

        _disposed = true;
    }

    ~EventPublisherManager()
    {
        try
        {
            Disposing();
        }
        catch (Exception ex)
        {
            // The finalizer must not throw, it only skips reporting the errors caused by stopping the application.
            if (!IsApplicationStopping)
                logger.LogError(ex, "Error while publishing the collected events on finalizing the publisher.");
        }
    }

    #endregion
}