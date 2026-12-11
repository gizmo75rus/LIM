using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Messages;

namespace LIM.LisAdapter.Application;

public static class OrderValidation
{
    public static IReadOnlyList<string> Validate(SubmitOrderRequest request)
    {
        // На внешней границе идентификатор теста LIM может быть разрешён по коду ЛИС позднее.
        var order = request.Order;
        var validationOrder = order?.Tests is null ? order : order with
        {
            Tests = order.Tests.Select(test => test is not null && test.TestId == Guid.Empty && !string.IsNullOrWhiteSpace(test.LisTestId)
                ? test with { TestId = new Guid("00000000-0000-0000-0000-000000000001") } : test).ToArray()!
        };
        var errors = OrderContractValidation.Validate(validationOrder).ToList();
        if (order?.Specimen?.CollectedAt is null || order.Specimen.CollectedAt.Value == default)
            errors.Add("Для пробирки требуется дата и время забора с часовым поясом (Specimen.CollectedAt).");
        if (request.Version < 1) errors.Add("Version должна быть положительной.");
        return errors;
    }
}
