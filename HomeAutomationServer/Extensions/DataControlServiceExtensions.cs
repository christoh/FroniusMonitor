namespace De.Hochstaetter.HomeAutomationServer.Extensions;

public static class DataControlServiceExtensions
{
    /// <summary>
    /// Withdraws every device <paramref name="isWithdrawn"/> picks. What a collector does when it stops, with the
    /// devices it published: it starts again when its settings change while the server runs, and a device the
    /// settings no longer name must not stay behind for every client that connects.
    /// </summary>
    public static ValueTask RemoveWhereAsync(this IDataControlService dataControlService, Func<ManagedDevice, bool> isWithdrawn, CancellationToken token = default) =>
        dataControlService.RemoveAsync([.. dataControlService.Entities.Where(e => isWithdrawn(e.Value)).Select(e => e.Key)], token);
}
