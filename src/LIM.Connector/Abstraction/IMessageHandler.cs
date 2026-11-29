using System;

namespace LIM.Connector.Abstraction
{
    /// <summary>
    /// Интерфейс обработчика сообщений
    /// </summary>
    public interface IMessageHandler : IAsyncDisposable
    {
        /// <summary>
        /// Событие, возникающее при получении сообщения
        /// </summary>
        event EventHandler<string>? MessageReceived;
        event EventHandler<string>? MessageSent;
        event EventHandler<string>? Error;
        Task DrainAsync(CancellationToken cancellationToken = default);
    }
}
