namespace LIM.SharedKernel.Contracts;

/// <summary>Конкретное назначение анализа в задании.</summary>
public interface IOrderedTest
{
    /// <summary>Идентификатор назначения, отдельный для повторного исследования.</summary>
    Guid Id { get; }

    string? ExternalId { get; }

    /// <summary>Идентификатор анализа в справочнике LIM.ApplicationCore.</summary>
    Guid TestId { get; }

    /// <summary>Код анализа, зафиксированный для данной версии назначения.</summary>
    string? InstrumentTestCode => null;

    /// <summary>Номер assay, зафиксированный для данной версии назначения.</summary>
    string? InstrumentAssayNumber => null;
}
