using LIM.SharedKernel.Enums;

namespace LIM.SharedKernel.Contracts;

public static class OrderContractValidation
{
    public static IReadOnlyList<string> Validate(IOrder? order)
    {
        var errors = new List<string>();
        if (order == null) { errors.Add("Order обязателен."); return errors; }
        if (order.Id == Guid.Empty) errors.Add("Order.Id обязателен.");
        if (order.ConsumerInstrumentId == Guid.Empty) errors.Add("ConsumerInstrumentId обязателен.");
        if (order.Specimen == null || string.IsNullOrWhiteSpace(order.Specimen.Barcode)) errors.Add("Barcode обязателен.");
        if (order.Specimen?.Barcode?.Any(char.IsControl) == true) errors.Add("Barcode не должен содержать управляющие символы.");
        if (order.Specimen != null && !Enum.IsDefined(order.Specimen.BiomaterialType)) errors.Add("Неизвестный тип биоматериала.");
        if (order.Tests == null || order.Tests.Count == 0) errors.Add("Требуется хотя бы один тест.");
        else
        {
            var ids = new HashSet<Guid>();
            foreach (var test in order.Tests)
            {
                if (test == null || test.Id == Guid.Empty || test.TestId == Guid.Empty) errors.Add("Назначение требует непустые Id и TestId.");
                else if (!ids.Add(test.Id)) errors.Add("Идентификаторы назначений повторяются.");
            }
        }
        var patient = order.PatientContext;
        if (patient == null) errors.Add("PatientContext обязателен.");
        else
        {
            if (!Enum.IsDefined(patient.Sex) || !Enum.IsDefined(patient.Pregnancy)) errors.Add("Неизвестный пол или статус беременности.");
            if (patient.Age is { } age && (age.Value < 0 || age.Unit == AgeUnit.Unknown || !Enum.IsDefined(age.Unit) || age.AsOf == default))
                errors.Add("Возраст требует неотрицательное значение, единицу и момент определения.");
        }
        return errors;
    }
}
