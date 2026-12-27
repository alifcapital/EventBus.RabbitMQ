using System.Diagnostics;
using EventBus.RabbitMQ.Instrumentation;
using EventBus.RabbitMQ.Instrumentation.Trace;

namespace EventBus.RabbitMQ.Tests.UnitTests.Instrumentation;

// It changes the static ShouldAttachEventPayload and ShouldAttachEventHeaders options, so it must not run in parallel with other fixtures.
[NonParallelizable]
public class EventBusTraceInstrumentationTests
{
    private const string Payload = "{\"Id\":1}";
    private const string Headers = "{\"TenantId\":\"1\"}";
    private ActivityListener _listener;
    private bool _originalShouldAttachEventPayload;
    private bool _originalShouldAttachEventHeaders;

    #region SetUp & TearDown

    [SetUp]
    public void Setup()
    {
        _originalShouldAttachEventPayload = EventBusTraceInstrumentation.ShouldAttachEventPayload;
        _originalShouldAttachEventHeaders = EventBusTraceInstrumentation.ShouldAttachEventHeaders;
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == EventBusTraceInstrumentation.InstrumentationName,
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(_listener);
    }

    [TearDown]
    public void TearDown()
    {
        EventBusTraceInstrumentation.ShouldAttachEventPayload = _originalShouldAttachEventPayload;
        EventBusTraceInstrumentation.ShouldAttachEventHeaders = _originalShouldAttachEventHeaders;
        _listener.Dispose();
    }

    #endregion

    #region AttachErrorWithEventData

    [Test]
    public void AttachErrorWithEventData_PayloadAttachingDisabled_ShouldAttachPayloadAndError()
    {
        EventBusTraceInstrumentation.ShouldAttachEventPayload = false;
        using var activity = EventBusTraceInstrumentation.StartActivity("test");
        var exception = new InvalidOperationException("Failed");

        EventBusTraceInstrumentation.AttachErrorWithEventData(activity, exception, () => Payload);

        Assert.That(activity.Status, Is.EqualTo(ActivityStatusCode.Error));
        Assert.That(activity.StatusDescription, Is.EqualTo("Failed"));
        Assert.That(activity.Events.Any(e => e.Name == "exception"), Is.True);
        Assert.That(GetPayloadEventsCount(activity), Is.EqualTo(1));
    }

    [Test]
    public void AttachErrorWithEventData_PayloadAttachingEnabled_ShouldNotAttachPayloadAgain()
    {
        EventBusTraceInstrumentation.ShouldAttachEventPayload = true;
        using var activity = EventBusTraceInstrumentation.StartActivity("test");

        EventBusTraceInstrumentation.AttachErrorWithEventData(activity, new Exception("Failed"), () => Payload);

        Assert.That(activity.Status, Is.EqualTo(ActivityStatusCode.Error));
        Assert.That(GetPayloadEventsCount(activity), Is.EqualTo(0));
    }

    [Test]
    public void AttachErrorWithEventData_ActivityIsNull_ShouldAttachPayloadToCurrentActivity()
    {
        EventBusTraceInstrumentation.ShouldAttachEventPayload = true;
        using var currentActivity = new Activity("current").Start();

        EventBusTraceInstrumentation.AttachErrorWithEventData(null, new Exception("Failed"), () => Payload);

        Assert.That(currentActivity.Status, Is.EqualTo(ActivityStatusCode.Error));
        Assert.That(GetPayloadEventsCount(currentActivity), Is.EqualTo(1));
    }

    [Test]
    public void AttachErrorWithEventData_GettingPayloadFails_ShouldNotThrow()
    {
        EventBusTraceInstrumentation.ShouldAttachEventPayload = false;
        using var activity = EventBusTraceInstrumentation.StartActivity("test");

        Assert.DoesNotThrow(() => EventBusTraceInstrumentation.AttachErrorWithEventData(activity,
            new Exception("Failed"), () => throw new InvalidOperationException()));
        Assert.That(activity.Status, Is.EqualTo(ActivityStatusCode.Error));
    }

    [Test]
    public void AttachErrorWithEventData_HeadersAttachingDisabled_ShouldAttachHeaders()
    {
        EventBusTraceInstrumentation.ShouldAttachEventHeaders = false;
        using var activity = EventBusTraceInstrumentation.StartActivity("test");

        EventBusTraceInstrumentation.AttachErrorWithEventData(activity, new Exception("Failed"), () => Payload,
            () => Headers);

        Assert.That(GetHeadersEventsCount(activity), Is.EqualTo(1));
    }

    [Test]
    public void AttachErrorWithEventData_HeadersAttachingEnabled_ShouldNotAttachHeadersAgain()
    {
        EventBusTraceInstrumentation.ShouldAttachEventHeaders = true;
        using var activity = EventBusTraceInstrumentation.StartActivity("test");

        EventBusTraceInstrumentation.AttachErrorWithEventData(activity, new Exception("Failed"), () => Payload,
            () => Headers);

        Assert.That(GetHeadersEventsCount(activity), Is.EqualTo(0));
    }

    [Test]
    public void AttachErrorWithEventData_GettingPayloadFails_ShouldStillAttachHeaders()
    {
        EventBusTraceInstrumentation.ShouldAttachEventPayload = false;
        EventBusTraceInstrumentation.ShouldAttachEventHeaders = false;
        using var activity = EventBusTraceInstrumentation.StartActivity("test");

        EventBusTraceInstrumentation.AttachErrorWithEventData(activity, new Exception("Failed"),
            () => throw new InvalidOperationException(), () => Headers);

        Assert.That(GetHeadersEventsCount(activity), Is.EqualTo(1));
    }

    #endregion

    #region Helper methods

    private static int GetHeadersEventsCount(Activity activity)
    {
        return activity.Events.Count(e => e.Name == $"{EventBusInvestigationTagNames.EventHeadersTag}: {Headers}");
    }


    private static int GetPayloadEventsCount(Activity activity)
    {
        return activity.Events.Count(e => e.Name == $"{EventBusInvestigationTagNames.EventPayloadTag}: {Payload}");
    }

    #endregion
}
