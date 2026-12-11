namespace LIM.LisAdapter.Api;

/// <summary>Уточнённое назначение для непривязанного результата.</summary>
public sealed record ManualResultMatchRequest(Guid OrderId, int OrderVersion, Guid OrderedTestId);
