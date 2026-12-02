using System.Net;
using De.Hochstaetter.HomeAutomationClient.Models;
using De.Hochstaetter.HomeAutomationClient.Models.Dialogs;
using De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;
using De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// What the Solar.web chart dialog asks the server for: the consumption of a month, a year or the whole history
/// together with its consumers, a day without them, and a balance that survives consumers that cannot be read.
/// </summary>
/// <remarks>
/// In the Avalonia collection, because the view model takes its web client from the one container of the process,
/// which <see cref="HeadlessAvalonia.Reset"/> replaces; the tests of that collection run one at a time.
/// </remarks>
[Collection(AvaloniaCollection.Name)]
public sealed class SolarWebChartViewModelTests
{
    private static readonly DateTime oct1 = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public Task The_consumption_of_a_month_loads_its_consumers_and_draws_them_beside_the_balance() => HeadlessAvalonia.RunAsync(async () =>
    {
        var fake = Install();
        var viewModel = NewViewModel(SolarWebInterval.Month, SolarWebView.Consumption);

        await viewModel.Initialize();

        Assert.Equal([(SolarWebInterval.Month, SolarWebView.Consumption), (SolarWebInterval.Month, SolarWebView.Consumers)], fake.Requests.Select(r => (r.Interval, r.View)).Order());
        Assert.Single(fake.Requests.Select(r => r.Date).Distinct());
        Assert.NotNull(viewModel.ChartModel);
        Assert.True(viewModel.ChartModel.HasConsumers);
        Assert.Contains(viewModel.ChartModel.Series, s => s is { Id: "fridge", Group: SolarWebChartModel.ConsumersGroup });
        Assert.Null(viewModel.BusyText);

        HeadlessAvalonia.Reset();
    });

    [Fact]
    public Task Consumers_that_fail_leave_the_balance_drawn_alone() => HeadlessAvalonia.RunAsync(async () =>
    {
        var logger = new RecordingLogger<SolarWebChartViewModel>();
        var fake = Install(services => services.AddSingleton<ILogger<SolarWebChartViewModel>>(logger));
        var answer = fake.Answer;
        fake.Answer = (interval, view, date) => view == SolarWebView.Consumers
            ? new ApiResult<SolarWebChart> { Status = HttpStatusCode.InternalServerError, Detail = "Solar.web is down" }
            : answer(interval, view, date);

        var viewModel = NewViewModel(SolarWebInterval.Year, SolarWebView.Consumption);
        await viewModel.Initialize();

        Assert.Equal(2, fake.Requests.Count);
        Assert.NotNull(viewModel.ChartModel);
        Assert.False(viewModel.ChartModel.HasConsumers);
        Assert.Equal(["FromGridToConsumer"], viewModel.ChartModel.Series.Select(s => s.Id));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("Solar.web is down"));

        HeadlessAvalonia.Reset();
    });

    [Fact]
    public Task A_day_and_the_production_load_the_chart_alone() => HeadlessAvalonia.RunAsync(async () =>
    {
        var fake = Install();

        foreach (var (interval, view) in ((SolarWebInterval, SolarWebView)[])[(SolarWebInterval.Day, SolarWebView.Consumption), (SolarWebInterval.Month, SolarWebView.Production)])
        {
            fake.Requests.Clear();
            var viewModel = NewViewModel(interval, view);
            await viewModel.Initialize();

            Assert.Equal([(interval, view)], fake.Requests.Select(r => (r.Interval, r.View)));
            Assert.NotNull(viewModel.ChartModel);
            Assert.False(viewModel.ChartModel.HasConsumers);
        }

        HeadlessAvalonia.Reset();
    });

    /// <summary>A web client that answers a consumption balance and one consumer for any period, put behind the container.</summary>
    private static FakeSolarWebWebClient Install(Action<IServiceCollection>? register = null)
    {
        var (service, fake) = FakeSolarWebWebClient.Create();

        fake.Answer = (interval, view, date) => FakeSolarWebWebClient.Ok(new SolarWebChart
        {
            Interval = interval,
            View = view,
            Period = date,
            Series = view == SolarWebView.Consumers
                ? [Column("fridge", "Fridge", 2)]
                : [Column("FromGridToConsumer", "FromGridToConsumer", 10)],
        });

        HeadlessAvalonia.Reset(services =>
        {
            services.AddSingleton(service);
            register?.Invoke(services);
        });

        return fake;
    }

    private static SolarWebChartViewModel NewViewModel(SolarWebInterval interval, SolarWebView view)
    {
        // Set before Initialize, so that only Initialize loads.
        var viewModel = new SolarWebChartViewModel(new DialogParameters { Title = "Solar.web" })
        {
            Interval = interval,
            View = view,
        };

        return viewModel;
    }

    private static SolarWebSeries Column(string id, string name, double value) => new()
    {
        Id = id,
        Name = name,
        ChartType = "column",
        Unit = "kWh",
        Points = [new SolarWebPoint { TimeUtc = oct1, Value = value }],
    };
}
