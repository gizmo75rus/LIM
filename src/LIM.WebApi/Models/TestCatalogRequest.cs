using FluentValidation;
using FluentValidation.Results;
using LIM.WebApp.Extensions;

namespace LIM.WebApp.Models;

public sealed record CreateTestCatalogRequest(
    int InstrumentId,
    string Name,
    string? LisTestId,
    string? MisTestId,
    string? Code = null,
    int? Number = null);

public sealed class CreateTestCatalogRequestValidator : AbstractValidator<CreateTestCatalogRequest>
{
    public CreateTestCatalogRequestValidator()
    {
        RuleFor(x => x.InstrumentId)
            .IsRequired("Не указан идентификатор прибора");

        RuleFor(x => x.Name)
            .IsRequired("Не указано наименование теста");
    }
}

public sealed record ModifyTestCatalogRequest(
    string Name,
    string? LisTestId,
    string? MisTestId,
    string? Code = null,
    int? Number = null);

public sealed class ModifyTestCatalogRequestValidator : AbstractValidator<ModifyTestCatalogRequest>
{
    public ModifyTestCatalogRequestValidator()
    {
        RuleFor(x => x.Name)
            .IsRequired("Не указано наименование теста");
    }
}
