using LIM.SharedKernel.Contracts;

namespace LIM.Connector.Core;

/// <summary>Рабочее представление канонического задания и проверенных кодов прибора.</summary>
public sealed record PreparedOrder(IOrder Order, IReadOnlyList<PreparedTest> Tests);
public sealed record PreparedTest(IOrderedTest Assignment, string Code, string AssayNumber);
