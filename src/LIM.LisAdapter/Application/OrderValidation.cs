using LIM.SharedKernel.Enums;

namespace LIM.LisAdapter.Application;

public static class OrderValidation
{
    public static IReadOnlyList<string> Validate(SubmitOrderRequest request)
    {
        var errors = new List<string>();
        if (request.Version < 1) errors.Add("Version должна быть положительной.");
        var order = request.Order;
        if (order is null) { errors.Add("Order обязателен."); return errors; }
        if (order.Id == Guid.Empty) errors.Add("Order.Id обязателен.");
        if (order.ConsumerInstrumentId == Guid.Empty) errors.Add("ConsumerInstrumentId обязателен.");
        if (order.Specimen is null || string.IsNullOrWhiteSpace(order.Specimen.Barcode))
            errors.Add("Barcode обязателен.");
        if (order.Specimen is not null && !Enum.IsDefined(order.Specimen.BiomaterialType))
            errors.Add("Неизвестный тип биоматериала.");
        if (order.Tests is null || order.Tests.Count == 0) errors.Add("Требуется хотя бы один тест.");
        else
        {
            var ids = new HashSet<Guid>();
            foreach (var test in order.Tests)
            {
                if (test is null || test.Id == Guid.Empty || test.TestId == Guid.Empty)
                    errors.Add("Назначение должно содержать непустые Id и TestId.");
                else if (!ids.Add(test.Id)) errors.Add("Идентификаторы назначений не должны повторяться.");
            }
        }
        var patient = order.PatientContext;
        if (patient is null) errors.Add("PatientContext обязателен; неизвестные сведения указываются явно.");
        else
        {
            if (!Enum.IsDefined(patient.Sex) || !Enum.IsDefined(patient.Pregnancy))
                errors.Add("Неизвестное значение пола или статуса беременности.");
            if (patient.Age is { } age && (age.Value < 0 || age.Unit == AgeUnit.Unknown ||
                !Enum.IsDefined(age.Unit) || age.AsOf == default))
                errors.Add("Возраст требует неотрицательное значение, единицу и момент определения.");
        }
        return errors;
    }
}
