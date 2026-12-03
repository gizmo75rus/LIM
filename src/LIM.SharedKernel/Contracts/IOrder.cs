namespace LIM.SharedKernel.Contracts;

/// <summary>
/// Задание экземпляру анализатора выполнить тесты из одной пробирки.
/// </summary>
public interface IOrder
{
    Guid Id { get; }
    string? ExternalOrderId { get; }
    Guid ConsumerInstrumentId { get; }

    ISpecimen Specimen { get; }
    IPatientContext PatientContext { get; }

    /// <summary>Непустой список назначений тестов.</summary>
    IReadOnlyList<IOrderedTest> Tests { get; }
}
