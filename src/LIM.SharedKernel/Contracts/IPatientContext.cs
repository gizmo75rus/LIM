using LIM.SharedKernel.Enums;

namespace LIM.SharedKernel.Contracts;

/// <summary>Данные пациента, необходимые для выбора референсных значений.</summary>
public interface IPatientContext
{
    Sex Sex { get; }

    /// <summary>Возраст; null означает отсутствие сведений.</summary>
    IPatientAge? Age { get; }

    PregnancyStatus Pregnancy { get; }
}
