using LIM.SharedKernel.Enums;

namespace LIM.SharedKernel.Contracts;

/// <summary>Возраст пациента на указанный момент времени.</summary>
public interface IPatientAge
{
    /// <summary>Неотрицательное значение возраста.</summary>
    int Value { get; }

    AgeUnit Unit { get; }
    DateTimeOffset AsOf { get; }
}
