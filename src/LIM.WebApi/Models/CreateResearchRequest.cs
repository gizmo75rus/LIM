using FluentValidation;
using FluentValidation.Results;
using LIM.WebApp.Extensions;

namespace LIM.WebApp.Models;

public sealed record CreateResearchRequest(
    Guid ConsumerInstrumentId,
    Guid TestId,
    string Name,
    string? LisTestId = null,
    string? MisTestId = null,
    string? Code = null,
    int? Number = null);

public sealed class CreateResearchRequestValidator : AbstractValidator<CreateResearchRequest>
{
    public CreateResearchRequestValidator()
    {
        RuleFor(x => x.ConsumerInstrumentId)
            .IsRequired("Не указан идентификатор экземпляра прибора");

        RuleFor(x => x.TestId)
            .IsRequired("Не указан идентификатор теста в мастер-справочнике");

        RuleFor(x => x.Name)
            .IsRequired("Не указано наименование теста");
    }
}
