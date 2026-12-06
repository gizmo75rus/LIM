namespace LIM.SharedKernel.Enums;

/// <summary>Состояние экземпляра коннектора.</summary>
public enum ConnectorState
{
    /// <summary>Создан, но ещё не запущен.</summary>
    Created = 0,

    /// <summary>Активно подключён к прибору и обрабатывает данные.</summary>
    Running = 1,

    /// <summary>Инициирована корректная остановка.</summary>
    Stopping = 2,

    /// <summary>Остановлен (корректно или после сбоя).</summary>
    Stopped = 3,

    /// <summary>Произошёл необработанный сбой.</summary>
    Failed = 4,

    /// <summary>Выполняется перезапуск после сбоя.</summary>
    Restarting = 5
}
