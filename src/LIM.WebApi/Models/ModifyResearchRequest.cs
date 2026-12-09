using FluentValidation;
using FluentValidation.Results;
using LIM.WebApp.Extensions;

namespace LIM.WebApp.Models;

public sealed record ModifyResearchRequest(
    string Name,
    string? LisTestId = null,
    string? MisTestId = null,
    string? Code = null,
    int? Number = null);

public sealed class ModifyResearchRequestValidator : AbstractValidator<ModifyResearchRequest>
{
    public ModifyResearchRequestValidator()
    {
        RuleFor(x => x.Name)
            .IsRequired("Не указано наименование теста");
    }
}
