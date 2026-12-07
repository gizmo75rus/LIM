using LIM.SharedKernel.Enums;

namespace LIM.SharedKernel.Contracts;

/// <summary>Пробирка, из которой выполняются назначенные тесты.</summary>
public interface ISpecimen
{
    /// <summary>Штрихкод с сохранением ведущих нулей и буквенных символов.</summary>
    string Barcode { get; }

    BiomaterialType BiomaterialType { get; }
}
