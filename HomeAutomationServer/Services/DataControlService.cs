namespace De.Hochstaetter.HomeAutomationServer.Services;

public class DataControlService(ILogger<DataControlService> logger) : IDataControlService
{
    public event EventHandler<DeviceUpdateEventArgs>? DeviceUpdate;

    private readonly Lock updateLock = new();

    // Do not use ConcurrentDictionary here to preserve the order
    private Dictionary<string, ManagedDevice> Entities { get; } = new();

    // A second hub can be greeting its caller while the first refresh discovers devices.
    // Keep the ordered list stable across awaits, sharing it between readers until the next change.
    private IReadOnlyDictionary<string, ManagedDevice>? snapshot;

    IReadOnlyDictionary<string, ManagedDevice> IDataControlService.Entities
    {
        get
        {
            lock (updateLock)
            {
                return snapshot ??= new Dictionary<string, ManagedDevice>(Entities);
            }
        }
    }

    public void AddOrUpdate(string id, ManagedDevice entity)
    {
        bool isNew;

        lock (updateLock)
        {
            isNew = !Entities.ContainsKey(id);
            Entities[id] = entity;
            snapshot = null;
        }

        var displayName = entity.Device is IHaveDisplayName haveDisplayName ? haveDisplayName.DisplayName : id;

        if (isNew)
        {
            logger.LogInformation("Adding new device {Device}", displayName);
        }
        else
        {
            logger.LogTrace("Updating device {Device}", displayName);
        }

        DeviceUpdate?.Invoke(this, new DeviceUpdateEventArgs(id, entity, isNew ? DeviceAction.Add : DeviceAction.Change));
    }

    public void AddOrUpdate(ManagedDevice entity) => AddOrUpdate(entity.Device.Id, entity);

    public async ValueTask RemoveAsync(IEnumerable<string> ids, CancellationToken token = default)
    {
        await Task.Run(() => ids.Apply(Remove), token).ConfigureAwait(false);
    }

    public void Remove(string id)
    {
        bool success;
        ManagedDevice? entity;

        lock (updateLock)
        {
            success = Entities.Remove(id, out entity);
            snapshot = null;
        }
        
        if (success && entity is not null)
        {
            logger.LogInformation("Removing device {Device}", entity.Device is IHaveDisplayName haveDisplayName ? haveDisplayName.DisplayName : id);
            DeviceUpdate?.Invoke(this, new DeviceUpdateEventArgs(id, entity, DeviceAction.Delete));
        }
        else
        {
            logger.LogTrace("Could not remove device {Device}", entity?.Device is IHaveDisplayName haveDisplayName ? haveDisplayName.DisplayName : id);
        }
    }

    public async ValueTask AddOrUpdateAsync(IEnumerable<ManagedDevice> entities, CancellationToken token = default)
    {
        await Task.Run(() => entities.Apply(AddOrUpdate), token).ConfigureAwait(false);
    }
}