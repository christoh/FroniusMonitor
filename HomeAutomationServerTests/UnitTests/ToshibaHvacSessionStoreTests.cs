using De.Hochstaetter.Fronius.Models.ToshibaAc;
using De.Hochstaetter.HomeAutomationServer.Models.Settings;
using De.Hochstaetter.HomeAutomationServer.Services;
using Microsoft.Extensions.Options;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The server's store of the Toshiba session: a session is written to <c>Settings.xml</c> for the account it was
/// obtained for, and only that one. The collector logs in with the connection it was started with, and the server
/// settings dialog can have put another account, or none, into the settings since; until the restart, a login of
/// the running collector is the old account's.
/// </summary>
[Collection("Settings")]
public sealed class ToshibaHvacSessionStoreTests : IDisposable
{
    private static readonly ILoggerFactory Loggers = LoggerFactory.Create(builder => builder.AddTestOutput());

    private readonly string fileName = Path.Combine(Path.GetTempPath(), $"ToshibaHvacSessionStoreTests-{Guid.NewGuid():N}.xml");

    private readonly Settings settings = new() { ToshibaHvac = new ToshibaHvacSettings { UserName = "ac@example.com", Password = "ac-pw" } };

    private readonly ToshibaHvacSessionStore store;

    public ToshibaHvacSessionStoreTests()
    {
        // SaveAsync without a name writes to this static; the "Settings" collection keeps the classes that point it
        // at their own temp file from deciding each other's.
        Settings.SettingsFileName = fileName;

        // As Program configures it: lazily, from whatever Settings.ToshibaHvac is when the value is built - which is
        // when the collector starts and reads it, and the monitor keeps that value from then on.
        var parameters = new ServiceCollection()
            .AddOptions()
            .Configure<ToshibaHvacDataCollectorParameters>(t => t.Connection = settings.ToshibaHvac)
            .BuildServiceProvider()
            .GetRequiredService<IOptionsMonitor<ToshibaHvacDataCollectorParameters>>();

        Assert.NotNull(parameters.CurrentValue.Connection);
        store = new ToshibaHvacSessionStore(settings, parameters, Loggers.CreateLogger<ToshibaHvacSessionStore>());
    }

    public void Dispose() => File.Delete(fileName);

    private static ToshibaHvacSession Session(string token) => new() { AccessToken = token };

    [Fact]
    public async Task The_session_of_the_account_in_the_settings_is_stored()
    {
        await store.SaveSessionAsync(Session("token"));

        Assert.Equal("token", store.Session!.AccessToken);
        Assert.Equal("token", Settings.Load(fileName).ToshibaHvac!.Session!.AccessToken);
    }

    [Fact]
    public async Task A_login_of_the_old_account_after_the_dialog_wrote_another_one_is_not_stored()
    {
        var dto = ServerSettingsMapper.ToDto(settings);
        dto.ToshibaHvac!.UserName = "other@example.com";
        ServerSettingsMapper.ApplyTo(settings, dto);

        await store.SaveSessionAsync(Session("old-account-token"));

        Assert.Null(store.Session);
        Assert.False(File.Exists(fileName));
    }

    [Fact]
    public async Task A_login_after_the_dialog_switched_the_section_off_does_not_bring_it_back()
    {
        var dto = ServerSettingsMapper.ToDto(settings);
        dto.ToshibaHvac = null;
        ServerSettingsMapper.ApplyTo(settings, dto);

        await store.SaveSessionAsync(Session("old-account-token"));

        Assert.Null(settings.ToshibaHvac);
        Assert.False(File.Exists(fileName));
    }
}
