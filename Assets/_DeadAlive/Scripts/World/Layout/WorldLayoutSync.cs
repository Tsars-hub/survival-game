using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Streams the serialized world layout from the server to joining clients in small chunks over named messages.
    /// Clients verify the content hash, cache the file and then initialize the world.
    /// </summary>
    public sealed class WorldLayoutSync
    {
        private const string MsgRequest = "DA_LayoutRequest";
        private const string MsgChunk = "DA_LayoutChunk";
        private const int ChunkSize = 3000;
        private const int ChunksPerFramePerClient = 6;
        private const float RetrySeconds = 10f;

        private NetworkManager _nm;
        private bool _server;

        // Server
        private readonly Dictionary<ulong, int> _sendCursor = new Dictionary<ulong, int>();
        private readonly List<ulong> _done = new List<ulong>();
        private readonly List<ulong> _keys = new List<ulong>();
        private Func<(byte[] bytes, ulong hash)> _source;

        // Client
        private ulong _expectedHash;
        private byte[] _buffer;
        private bool[] _got;
        private int _gotCount, _chunkCount;
        private float _lastActivity;
        private bool _requested;

        public float ClientProgress => _chunkCount > 0 ? _gotCount / (float)_chunkCount : 0f;
        public int ClientTotalBytes => _buffer != null ? _buffer.Length : 0;
        public bool ClientBusy => _requested;
        public event Action<WorldLayout, byte[]> ClientCompleted;

        public void Register(NetworkManager nm, bool server, Func<(byte[] bytes, ulong hash)> serverSource)
        {
            _nm = nm; _server = server; _source = serverSource;
            if (_nm == null || _nm.CustomMessagingManager == null) return;
            if (server) _nm.CustomMessagingManager.RegisterNamedMessageHandler(MsgRequest, OnRequest);
            else _nm.CustomMessagingManager.RegisterNamedMessageHandler(MsgChunk, OnChunk);
        }

        public void Unregister()
        {
            if (_nm == null || _nm.CustomMessagingManager == null) return;
            if (_server) _nm.CustomMessagingManager.UnregisterNamedMessageHandler(MsgRequest);
            else _nm.CustomMessagingManager.UnregisterNamedMessageHandler(MsgChunk);
        }

        #region Server
        private void OnRequest(ulong sender, FastBufferReader reader)
        {
            _sendCursor[sender] = 0; // (re)start from the beginning
            Debug.Log($"[WorldLayoutSync] Client {sender} requested the world layout.");
        }

        /// <summary>Server, every frame: sends a few chunks to each requesting client once the layout exists.</summary>
        public void ServerPump()
        {
            if (!_server || _sendCursor.Count == 0 || _source == null) return;
            var (bytes, hash) = _source();
            if (bytes == null) return; // still generating
            int total = (bytes.Length + ChunkSize - 1) / ChunkSize;
            _done.Clear();
            _keys.Clear();
            _keys.AddRange(_sendCursor.Keys);
            foreach (var client in _keys)
            {
                if (!_nm.ConnectedClients.ContainsKey(client)) { _done.Add(client); continue; }
                int cursor = _sendCursor[client];
                for (int n = 0; n < ChunksPerFramePerClient && cursor < total; n++, cursor++)
                {
                    int offset = cursor * ChunkSize, len = Mathf.Min(ChunkSize, bytes.Length - offset);
                    using var w = new FastBufferWriter(len + 32, Allocator.Temp);
                    w.WriteValueSafe(hash);
                    w.WriteValueSafe(bytes.Length);
                    w.WriteValueSafe(cursor);
                    w.WriteValueSafe(len);
                    w.WriteBytesSafe(bytes, len, offset);
                    _nm.CustomMessagingManager.SendNamedMessage(MsgChunk, client, w, NetworkDelivery.ReliableFragmentedSequenced);
                }
                _sendCursor[client] = cursor;
                if (cursor >= total) _done.Add(client);
            }
            foreach (var c in _done) _sendCursor.Remove(c);
        }
        #endregion

        #region Client
        public void ClientRequest(ulong expectedHash)
        {
            _expectedHash = expectedHash;
            _buffer = null; _got = null; _gotCount = 0; _chunkCount = 0;
            _requested = true;
            _lastActivity = Time.unscaledTime;
            using var w = new FastBufferWriter(16, Allocator.Temp);
            w.WriteValueSafe(expectedHash);
            _nm.CustomMessagingManager.SendNamedMessage(MsgRequest, NetworkManager.ServerClientId, w, NetworkDelivery.Reliable);
            Debug.Log($"[WorldLayoutSync] Requesting layout {LayoutHash.ToHex(expectedHash)} from the server.");
        }

        /// <summary>Client, every frame: retries a stalled download.</summary>
        public void ClientPump()
        {
            if (_requested && Time.unscaledTime - _lastActivity > RetrySeconds)
            {
                Debug.LogWarning("[WorldLayoutSync] Layout download stalled; retrying.");
                ClientRequest(_expectedHash);
            }
        }

        private void OnChunk(ulong sender, FastBufferReader reader)
        {
            if (!_requested) return;
            reader.ReadValueSafe(out ulong hash);
            reader.ReadValueSafe(out int totalBytes);
            reader.ReadValueSafe(out int index);
            reader.ReadValueSafe(out int len);
            if (hash != _expectedHash || totalBytes <= 0) return;
            if (_buffer == null || _buffer.Length != totalBytes)
            {
                _buffer = new byte[totalBytes];
                _chunkCount = (totalBytes + ChunkSize - 1) / ChunkSize;
                _got = new bool[_chunkCount];
                _gotCount = 0;
            }
            if (index < 0 || index >= _chunkCount || _got[index]) return;
            reader.ReadBytesSafe(ref _buffer, len, index * ChunkSize);
            _got[index] = true;
            _gotCount++;
            _lastActivity = Time.unscaledTime;
            if (_gotCount < _chunkCount) return;

            _requested = false;
            var layout = LayoutSerializer.Deserialize(_buffer);
            if (layout == null || layout.contentHash != _expectedHash)
            {
                Debug.LogWarning("[WorldLayoutSync] Downloaded layout failed verification; requesting again.");
                ClientRequest(_expectedHash);
                return;
            }
            LayoutCache.Store(_buffer, _expectedHash);
            Debug.Log($"[WorldLayoutSync] Layout downloaded and verified ({_buffer.Length / 1024f:F0} KB).");
            ClientCompleted?.Invoke(layout, _buffer);
        }
        #endregion
    }
}
