using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using De.Hochstaetter.HomeAutomationClient.Contracts;
using De.Hochstaetter.HomeAutomationClient.Models;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

/// <summary>
/// An <see cref="IWebClientService"/> that answers only <see cref="IWebClientService.GetSolarWebChart"/>, from
/// <see cref="Answer"/>, and records every request. Built as a <see cref="DispatchProxy"/>, because the interface
/// has some forty members and a Solar.web chart test uses one of them; any other call fails the test loudly.
/// </summary>
public class FakeSolarWebWebClient : DispatchProxy
{
    /// <summary>The requests in the order they came, as interval, view and date.</summary>
    public ConcurrentQueue<(SolarWebInterval Interval, SolarWebView View, DateOnly Date)> Requests { get; } = new();

    /// <summary>What a request is answered with. The default answers every view with an empty chart.</summary>
    public Func<SolarWebInterval, SolarWebView, DateOnly, ApiResult<SolarWebChart>> Answer { get; set; } =
        (interval, view, date) => Ok(new SolarWebChart { Interval = interval, View = view, Period = date });

    /// <summary>
    /// Where set, what a request is answered with instead of <see cref="Answer"/>, as a task, so that a test can hold
    /// one answer back (a <see cref="TaskCompletionSource{TResult}"/>) while the other arrives.
    /// </summary>
    public Func<SolarWebInterval, SolarWebView, DateOnly, Task<ApiResult<SolarWebChart>>>? AnswerAsync { get; set; }

    public static ApiResult<SolarWebChart> Ok(SolarWebChart chart) => new() { Status = HttpStatusCode.OK, Payload = chart };

    public static (IWebClientService Service, FakeSolarWebWebClient Fake) Create()
    {
        var service = Create<IWebClientService, FakeSolarWebWebClient>();
        return (service, (FakeSolarWebWebClient)(object)service);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IDisposable.Dispose))
        {
            return null;
        }

        if (targetMethod?.Name != nameof(IWebClientService.GetSolarWebChart) || args == null)
        {
            throw new NotSupportedException($"{nameof(FakeSolarWebWebClient)} does not fake {targetMethod?.Name}.");
        }

        var (interval, view, date) = ((SolarWebInterval)args[0]!, (SolarWebView)args[1]!, (DateOnly)args[2]!);
        Requests.Enqueue((interval, view, date));
        return AnswerAsync?.Invoke(interval, view, date) ?? Task.FromResult(Answer(interval, view, date));
    }
}
