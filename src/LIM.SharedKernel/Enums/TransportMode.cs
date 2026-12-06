namespace LIM.SharedKernel.Enums;

/// <summary>Роль коннектора в TCP-соединении с прибором.</summary>
public enum TransportMode
{
    /// <summary>Коннектор ожидает входящего подключения от прибора.</summary>
    Server = 0,

    /// <summary>Коннектор инициирует подключение к прибору.</summary>
    Client = 1
}
