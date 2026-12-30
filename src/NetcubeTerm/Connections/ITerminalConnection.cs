using System;

namespace NetcubeTerm.Connections
{
    public interface ITerminalConnection : IDisposable
    {
        /// <summary>Raised on a background thread. Blocking in the handler slows the remote side down.</summary>
        event Action<byte[]>? Data;
        /// <summary>Raised at most once, on a background thread, with a reason to show.</summary>
        event Action<string>? Closed;
        /// <summary>Valid once closed: the connection broke, as opposed to being ended by the other side.</summary>
        bool Lost { get; }
        /// <summary>Blocks until connected; call it on a background thread.</summary>
        void Connect(int cols, int rows);
        void Send(byte[] data);
        void Resize(int cols, int rows);
    }
}
