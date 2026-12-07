namespace De.Hochstaetter.HomeAutomationServer.Services.Modbus;

/// <summary>
/// The server's own Modbus TCP server: every power meter the collectors publish is a SunSpec meter on it, at the
/// Modbus address its mapping gives it.
/// </summary>
/// <remarks>
/// It starts again when its settings change - the address it listens on, or the mappings. The units are added as
/// their meters are next published rather than when the server starts (<see cref="units"/>), so after a restart
/// each meter is back with its next update, at the address the mappings give it now.
/// </remarks>
public class ModbusServerService(
    SettingsChangeTracker tracker,
    ILogger<ModbusServerService> logger,
    IDataControlService dataControlService,
    IOptionsMonitor<ModbusServerServiceParameters> options
) : IHomeAutomationRunner
{
    /// <summary>
    /// The Modbus addresses the running <see cref="server"/> has a unit for. Asked instead of
    /// <see cref="DeviceAction.Add"/>: a meter is added to the collectors once, but this server may have started
    /// again since - on other settings - and then has no unit for it, although all it will hear of the meter
    /// from now on is <see cref="DeviceAction.Change"/>. Touched only under the lock of <see cref="server"/>.
    /// </summary>
    private readonly HashSet<byte> units = [];

    private ModbusTcpServer? server;
    private SettingsReaction<ModbusServerServiceParameters>? settingsReaction;
    private ushort maxAddress; //TODO: must be per device

    private ModbusServerServiceParameters Parameters => options.CurrentValue ?? throw new ArgumentNullException(nameof(options), @$"{nameof(options)} are not configured");

    [SuppressMessage("ReSharper", "InconsistentlySynchronizedField")]
    public async Task StartAsync(CancellationToken token = default)
    {
        await StopAsync(token).ConfigureAwait(false);
        settingsReaction ??= options.RestartOnChange(this, tracker, logger);

        await Task.Run(() =>
        {
            server = new ModbusTcpServer(logger, true)
            {
                MaxConnections = 0,

                RequestValidator = (modbusAddress, functionCode, startingRegister, numberOfRegisters) =>
                {
                    if (functionCode != ModbusFunctionCode.ReadHoldingRegisters)
                    {
                        logger.LogWarning("Client requested {FunctionCode} for address {ModbusAddress}: {ModbusExceptionCode}", functionCode, modbusAddress, ModbusExceptionCode.IllegalFunction);
                        return ModbusExceptionCode.IllegalFunction;
                    }

                    if (startingRegister < 40000 || startingRegister + numberOfRegisters > maxAddress)
                    {
                        logger.LogWarning
                        (
                            "Client tried to read {NumberOfRegisters} register(s) starting at {StartingRegister} from address {ModbusAddress}: {ModbusExceptionCode}",
                            numberOfRegisters,
                            startingRegister,
                            modbusAddress,
                            ModbusExceptionCode.IllegalDataAddress
                        );

                        return ModbusExceptionCode.IllegalDataAddress;
                    }

                    return ModbusExceptionCode.OK;
                }
            };

            logger.LogInformation
            (
                "Starting server on {IpAddress}:{Port}",
                Parameters.EndPoint.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{Parameters.EndPoint.Address}]" : Parameters.EndPoint.Address,
                Parameters.EndPoint.Port
            );

            server.Start(new ModbusTcpClientProvider(Parameters.EndPoint));
            dataControlService.DeviceUpdate += OnDeviceUpdate;
        }, token).ConfigureAwait(false);
    }

    [SuppressMessage("ReSharper", "InconsistentlySynchronizedField")]
    public Task StopAsync(CancellationToken token = default) => Task.Run(() =>
    {
        dataControlService.DeviceUpdate -= OnDeviceUpdate;

        if (server is { } stopped)
        {
            // Under the lock the updates write under, so that none of them is in the middle of the registers
            // while they are taken away.
            lock (stopped.Lock)
            {
                units.Clear();
                server = null;
            }

            stopped.Dispose();
        }
    }, token);

    //TODO: Extend to handle 3 phase power meters and probably other devices
    private void OnDeviceUpdate(object? s, DeviceUpdateEventArgs e)
    {
        switch (e.Device.Device)
        {
            // Before the single phase case, which it would otherwise match: a three phase consumer is an
            // IPowerMeter1P too, and served as a single phase meter it would put a third of the truth on the
            // bus. Nothing serves three phase consumers yet - see the TODO above - so a Wattpilot goes nowhere.
            case IPowerConsumer3P:
                break;

            case IPowerMeter1P { CanMeasurePower: true, EnergyConsumed: > 0 } meter:
            {
                var mapping = Parameters.Mappings.SingleOrDefault(m => string.Equals(m.SerialNumber, meter.SerialNumber, StringComparison.Ordinal));

                if (mapping == null)
                {
                    if (!Parameters.AutoMap)
                    {
                        logger.LogWarning("Power meter {DisplayName} ({SerialNumber}) has no Modbus mapping", meter.DisplayName, meter.SerialNumber);
                        return;
                    }

                    if (string.IsNullOrWhiteSpace(meter.SerialNumber))
                    {
                        logger.LogError("Cannot auto map add {DisplayName} ({SerialNumber}). Serial number is null or empty", meter.DisplayName, meter.SerialNumber);
                        return;
                    }

                    byte modbusAddress = 2;

                    for (; modbusAddress < byte.MaxValue; modbusAddress++)
                    {
                        if (modbusAddress is < 15 or > 83 && !Parameters.Mappings.Select(m => m.ModbusAddress).Contains(modbusAddress))
                        {
                            break;
                        }
                    }

                    // Into the list of the settings themselves, which is what Mappings is: the mapping is in
                    // the file from the next time it is saved, and in the settings dialog at once.
                    mapping = new() { ModbusAddress = modbusAddress, Phase = 1, SerialNumber = meter.SerialNumber };
                    Parameters.Mappings.Add(mapping);
                    logger.LogInformation("Auto mapped {DisplayName} ({SerialNumber}) to modbus address {ModbusAddress}", meter.DisplayName, meter.SerialNumber, mapping.ModbusAddress);
                }

                UpdateMeter1P(meter, mapping, e.DeviceAction);
                break;
            }

            case SunSpecMeter meter:
            {
                var mapping = Parameters.Mappings.SingleOrDefault(m => string.Equals(m.SerialNumber, meter.SerialNumber, StringComparison.Ordinal));

                if (mapping == null)
                {
                    logger.LogWarning("Power meter {DisplayName} ({SerialNumber}) has no Modbus mapping", meter.DisplayName, meter.SerialNumber);
                    break;
                }

                UpdateSunSpecMeter(meter, mapping, e.DeviceAction);
                break;
            }
        }
    }

    private void UpdateSunSpecMeter(SunSpecMeter meter, ModbusMapping mapping, DeviceAction deviceAction)
    {
        if (server is not { } running)
        {
            return;
        }

        lock (running.Lock)
        {
            if (PrepareUnit(running, meter, mapping, deviceAction))
            {
                WriteModbus(running, mapping, meter.Models.ToArray());
            }
        }
    }

    /// <summary>
    /// Sees to it that <paramref name="running"/> has a unit for <paramref name="mapping"/> where the meter is
    /// there, and none where it has gone. Whoever calls this holds the lock of <paramref name="running"/>.
    /// </summary>
    /// <returns>Whether there is a unit to write the meter to.</returns>
    private bool PrepareUnit(ModbusTcpServer running, IHaveDisplayName meter, ModbusMapping mapping, DeviceAction deviceAction)
    {
        // Stopped while this update was waiting for the lock.
        if (!ReferenceEquals(server, running))
        {
            return false;
        }

        if (deviceAction == DeviceAction.Delete)
        {
            if (units.Remove(mapping.ModbusAddress))
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Removing power meter {DisplayName} at modbus address {ModbusAddress}", meter.DisplayName, mapping.ModbusAddress);
                }

                running.RemoveUnit(mapping.ModbusAddress);
            }

            return false;
        }

        if (units.Add(mapping.ModbusAddress))
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Adding power meter {DisplayName} at modbus address {ModbusAddress}", meter.DisplayName, mapping.ModbusAddress);
            }

            running.AddUnit(mapping.ModbusAddress);
        }

        return true;
    }

    private void UpdateMeter1P(IPowerMeter1P meter, ModbusMapping mapping, DeviceAction deviceAction)
    {
        if (server is not { } running)
        {
            return;
        }

        var sunSpecCommonBlock = new SunSpecCommonBlock(0)
        {
            ModbusAddress = mapping.ModbusAddress,
            SerialNumber = meter.SerialNumber,
            Manufacturer = meter.Manufacturer,
            ModelName = meter.Model,
            Options = "<secondary>",
            Version = meter.DeviceVersion
        };

        var sunSpecMeter = new SunSpecMeterFloat(213, 0)
        {
            TotalCurrent = meter.Current,
            PhaseVoltageAverage = meter.Voltage,
            //Frequency = 50,
            ActivePowerSum = meter.ActivePower,
            //EnergyActiveProduced = 0,
            EnergyActiveConsumed = meter.EnergyConsumed
        };

        logger.LogTrace("{DeviceAction}: {DisplayName}: {Power} W / {Voltage} V / {Current} A / {Energy} Wh", deviceAction, meter.DisplayName, meter.ActivePower, meter.Voltage, meter.Current, meter.EnergyConsumed);

        //switch (mapping.Phase)
        //{
        //    case 1:
        //        sunSpecMeter.CurrentL1 = meter.Current;
        //        sunSpecMeter.PhaseVoltageL1 = meter.Voltage;
        //        sunSpecMeter.ActivePowerL1 = meter.ActivePower;
        //        break;

        //    case 2:
        //        sunSpecMeter.CurrentL2 = meter.Current;
        //        sunSpecMeter.PhaseVoltageL2 = meter.Voltage;
        //        sunSpecMeter.ActivePowerL2 = meter.ActivePower;
        //        break;

        //    case 3:
        //        sunSpecMeter.CurrentL3 = meter.Current;
        //        sunSpecMeter.PhaseVoltageL3 = meter.Voltage;
        //        sunSpecMeter.ActivePowerL3 = meter.ActivePower;
        //        break;
        //}

        lock (running.Lock)
        {
            if (PrepareUnit(running, meter, mapping, deviceAction))
            {
                WriteModbus(running, mapping, sunSpecCommonBlock, sunSpecMeter);
            }
        }
    }

    private unsafe void WriteModbus(ModbusTcpServer running, ModbusMapping mapping, params SunSpecModelBase[] models)
    {
        var registers = running.GetHoldingRegisters(mapping.ModbusAddress);
        registers.WriteString(40000, 2, "SunS");
        ushort absoluteRegister = 40002;

        foreach (var model in models)
        {
            registers.SetBigEndian(absoluteRegister++, model.ModelNumber);
            registers.SetBigEndian(absoluteRegister++, model.DataLength);

            fixed (short* registerPointer = registers[absoluteRegister..])
            fixed (byte* dataPointer = model.RawData.Span)
            {
                Buffer.MemoryCopy(dataPointer, registerPointer, registers[absoluteRegister..].Length, model.RawData.Length);
            }

            absoluteRegister += model.DataLength;
        }

        registers.SetBigEndian<ushort>(absoluteRegister++, 0xffff);
        registers.SetBigEndian<short>(absoluteRegister++, 0);
        maxAddress = absoluteRegister;
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            settingsReaction?.Dispose();

            try
            {
                StopAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not stop {Service}", GetType().Name);
            }
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
