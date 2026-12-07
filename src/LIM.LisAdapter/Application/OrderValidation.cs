using LIM.SharedKernel.Contracts;

namespace LIM.LisAdapter.Application;

public static class OrderValidation
{
    public static IReadOnlyList<string> Validate(SubmitOrderRequest request)
    {
        var errors = OrderContractValidation.Validate(request.Order).ToList();
        if (request.Version < 1) errors.Add("Version должна быть положительной.");
        return errors;
    }
}
