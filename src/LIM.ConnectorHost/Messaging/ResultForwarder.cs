using LIM.SharedKernel.Messages;
using Microsoft.Extensions.Logging;
using Rebus.Bus;

namespace LIM.ConnectorHost.Messaging;

/// <summary>
/// Перенаправляет результаты коннектора в LIS через RabbitMQ.
/// </summary>
public class ResultForwarder
{
    private readonly IBus _bus;
    private readonly ILogger<ResultForwarder> _logger;

    public ResultForwarder(IBus bus, ILogger<ResultForwarder> logger)
    {
        _bus = bus;
        _logger = logger;
    }

    /// <summary>
    /// Публикует полученный результат теста в RabbitMQ.
    /// </summary>
    public async Task ForwardTestResultAsync(Guid consumerInstrumentId, string barcode,
        string testCode, string value, string units, string rawMessage)
    {
        var receivedResult = new ReceivedTestResult
        {
            ConsumerInstrumentId = consumerInstrumentId,
            Barcode = barcode,
            InstrumentTestCode = testCode,
            Value = new ResultValueData { RawValue = value, Unit = units },
            ReceivedAt = DateTimeOffset.UtcNow,
            Comments = [rawMessage]
        };

        try
        {
            await _bus.Publish(receivedResult);
            _logger.LogDebug("Forwarded test result for instrument {InstrumentId}, barcode {Barcode}",
                consumerInstrumentId, barcode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to forward test result for instrument {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }

    /// <summary>
    /// Публикует результат контроля качества в RabbitMQ.
    /// </summary>
    public async Task ForwardQualityControlResultAsync(Guid consumerInstrumentId, string controlMaterialCode,
        string controlMaterialName, string lotNumber, string testCode, string value,
        string mean, string stdDev, string units, string flag, string rawMessage)
    {
        var qcResult = new ReceivedQualityControlResult
        {
            ConsumerInstrumentId = consumerInstrumentId,
            ControlMaterialCode = controlMaterialCode,
            ControlMaterialName = controlMaterialName,
            LotNumber = lotNumber,
            InstrumentTestCode = testCode,
            Value = new ResultValueData { RawValue = value, Unit = units },
            ReceivedAt = DateTimeOffset.UtcNow,
            Comments = [rawMessage]
        };

        try
        {
            await _bus.Publish(qcResult);
            _logger.LogDebug("Forwarded QC result for instrument {InstrumentId}, control {ControlMaterial}",
                consumerInstrumentId, controlMaterialCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to forward QC result for instrument {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }
}
