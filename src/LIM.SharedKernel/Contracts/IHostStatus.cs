namespace LIM.SharedKernel.Contracts;

/// <summary>
/// Состояние хоста коннекторов, отправляемое в менеджмент оборудования.
/// </summary>
public interface IHostStatus
{
    /// <summary>Идентификатор хоста (UUID, генерируется при первом запуске).</summary>
    string HostId { get; }

    /// <summary>Момент подключения к инфраструктуре (RabbitMQ, Redis).</summary>
    DateTimeOffset ConnectedAt { get; }

    /// <summary>Состояния назначенных приборов.</summary>
    IReadOnlyList<InstrumentStatus> Instruments { get; }
}
