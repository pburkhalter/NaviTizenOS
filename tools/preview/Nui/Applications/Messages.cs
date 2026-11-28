using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Preview;

namespace Tizen.Applications
{
    /// <summary>A Tizen bundle: string, string-list and byte items by key.</summary>
    public class Bundle : IDisposable
    {
        readonly Dictionary<string, object> items = new Dictionary<string, object>();

        public Bundle() { }

        public int Count => items.Count;
        public IEnumerable<string> Keys => items.Keys.ToList();
        public bool Contains(string key) => items.ContainsKey(key);
        public void AddItem(string key, string value) => items[key] = value;
        public void AddItem(string key, IEnumerable<string> value) => items[key] = value.ToList();
        public void AddItem(string key, byte[] value) => items[key] = (byte[])value.Clone();
        public object GetItem(string key) => items.TryGetValue(key, out var v) ? v : throw new ArgumentException("key not found: " + key);
        public T GetItem<T>(string key) => (T)GetItem(key);
        public bool Is<T>(string key) => items.TryGetValue(key, out var v) && v is T;
        public bool RemoveItem(string key) => items.Remove(key);

        public bool TryGetItem(string key, out string value)
        {
            if (items.TryGetValue(key, out var v) && v is string s) { value = s; return true; }
            value = null;
            return false;
        }

        public bool TryGetItem(string key, out IEnumerable<string> value)
        {
            if (items.TryGetValue(key, out var v) && v is List<string> l) { value = l; return true; }
            value = null;
            return false;
        }

        public bool TryGetItem(string key, out byte[] value)
        {
            if (items.TryGetValue(key, out var v) && v is byte[] b) { value = b; return true; }
            value = null;
            return false;
        }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { }
    }
}

namespace Tizen.Applications.Messages
{
    /// <summary>
    /// A message port. The preview has no other process (no background service): Listen works and never receives;
    /// Send fails as with a remote port that does not exist.
    /// </summary>
    public class MessagePort : IDisposable
    {
        public MessagePort(string portName, bool trusted)
        {
            if (string.IsNullOrEmpty(portName)) throw new ArgumentException("portName");
            PortName = portName;
            Trusted = trusted;
        }

        public string PortName { get; }
        public bool Trusted { get; }
        public bool Listening { get; private set; }

        public event EventHandler<MessageReceivedEventArgs> MessageReceived;

        public void Listen()
        {
            if (Listening) throw new InvalidOperationException("Already listening");
            Listening = true;
            Host.NoteOnce("port:" + PortName, $"message port '{PortName}' listens (nothing sends to it in the preview)");
        }

        public void StopListening() => Listening = false;

        public void Send(Bundle message, string remoteAppId, string remotePortName) => Send(message, remoteAppId, remotePortName, Trusted);

        public void Send(Bundle message, string remoteAppId, string remotePortName, bool trusted) =>
            throw new InvalidOperationException($"The remote application '{remoteAppId}' (port '{remotePortName}') is not running in the preview");

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { Listening = false; }

        internal void Deliver(Bundle message) => MessageReceived?.Invoke(this, new MessageReceivedEventArgs { Message = message });
    }

    public class MessageReceivedEventArgs : EventArgs
    {
        public MessageReceivedEventArgs() { }
        public Bundle Message { get; internal set; }
    }
}
