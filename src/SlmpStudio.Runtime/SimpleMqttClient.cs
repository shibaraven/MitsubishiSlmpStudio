using System;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace SlmpStudio.Runtime
{
    internal sealed class SimpleMqttClient : IDisposable
    {
        private TcpClient _tcp;
        private NetworkStream _stream;
        private ushort _packetId;

        public bool Connected { get { return _tcp != null && _tcp.Connected; } }

        public void Connect(string host, int port, string clientId, string userName, string password)
        {
            Connect(host, port, clientId, userName, password, null, null);
        }

        public void Connect(string host, int port, string clientId, string userName, string password, string willTopic, byte[] willPayload)
        {
            Dispose();
            _tcp = new TcpClient();
            _tcp.ReceiveTimeout = 5000;
            _tcp.SendTimeout = 5000;
            _tcp.Connect(host, port);
            _stream = _tcp.GetStream();

            using (var body = new MemoryStream())
            {
                WriteUtf8(body, "MQTT");
                body.WriteByte(4);
                byte flags = 0x02; // clean session
                if (!string.IsNullOrWhiteSpace(willTopic)) flags |= 0x04;
                if (!string.IsNullOrEmpty(userName)) flags |= 0x80;
                if (!string.IsNullOrEmpty(password)) flags |= 0x40;
                body.WriteByte(flags);
                body.WriteByte(0);
                body.WriteByte(30);
                WriteUtf8(body, string.IsNullOrWhiteSpace(clientId) ? "SlmpStudioRuntime" : clientId);
                if (!string.IsNullOrWhiteSpace(willTopic))
                {
                    WriteUtf8(body, willTopic);
                    WriteBinary(body, willPayload ?? new byte[0]);
                }
                if (!string.IsNullOrEmpty(userName)) WriteUtf8(body, userName);
                if (!string.IsNullOrEmpty(password)) WriteUtf8(body, password);

                WritePacket(0x10, body.ToArray());
            }

            int first = _stream.ReadByte();
            int len = ReadRemainingLength(_stream);
            if (first != 0x20 || len < 2) throw new IOException("MQTT CONNACK invalid");
            int ackFlags = _stream.ReadByte();
            int code = _stream.ReadByte();
            for (int i = 2; i < len; i++) _stream.ReadByte();
            if (code != 0) throw new IOException("MQTT CONNACK failed: " + code + " flags=" + ackFlags);
        }

        public void Subscribe(string topic)
        {
            if (!Connected) throw new IOException("MQTT not connected");
            ushort id = NextPacketId();
            using (var body = new MemoryStream())
            {
                body.WriteByte((byte)(id >> 8));
                body.WriteByte((byte)(id & 0xFF));
                WriteUtf8(body, topic);
                body.WriteByte(0); // QoS 0
                WritePacket(0x82, body.ToArray());
            }

            while (true)
            {
                var packet = ReadPacket();
                if (packet != null && packet.Type == 9) return;
            }
        }

        public void Publish(string topic, byte[] payload)
        {
            if (!Connected) throw new IOException("MQTT not connected");
            using (var body = new MemoryStream())
            {
                WriteUtf8(body, topic);
                if (payload != null && payload.Length > 0) body.Write(payload, 0, payload.Length);
                WritePacket(0x30, body.ToArray());
            }
        }

        public bool TryReadPublish(out string topic, out byte[] payload)
        {
            topic = null;
            payload = null;
            if (!Connected || _stream == null || !_stream.DataAvailable) return false;
            var packet = ReadPacket();
            if (packet == null || packet.Type != 3) return false;
            int offset = 0;
            if (packet.Body.Length < 2) return false;
            int len = (packet.Body[offset] << 8) | packet.Body[offset + 1];
            offset += 2;
            if (len < 0 || offset + len > packet.Body.Length) return false;
            topic = Encoding.UTF8.GetString(packet.Body, offset, len);
            offset += len;
            payload = new byte[packet.Body.Length - offset];
            Array.Copy(packet.Body, offset, payload, 0, payload.Length);
            return true;
        }

        public void Disconnect()
        {
            if (_stream != null)
            {
                try { WritePacket(0xE0, new byte[0]); } catch { }
            }
            Dispose();
        }

        public void Dispose()
        {
            if (_stream != null)
            {
                try { _stream.Close(); } catch { }
                _stream = null;
            }
            if (_tcp != null)
            {
                try { _tcp.Close(); } catch { }
                _tcp = null;
            }
        }

        private void WritePacket(byte header, byte[] body)
        {
            _stream.WriteByte(header);
            WriteRemainingLength(_stream, body == null ? 0 : body.Length);
            if (body != null && body.Length > 0) _stream.Write(body, 0, body.Length);
            _stream.Flush();
        }

        private static void WriteUtf8(Stream stream, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            WriteBinary(stream, bytes);
        }

        private static void WriteBinary(Stream stream, byte[] bytes)
        {
            bytes = bytes ?? new byte[0];
            stream.WriteByte((byte)(bytes.Length >> 8));
            stream.WriteByte((byte)(bytes.Length & 0xFF));
            stream.Write(bytes, 0, bytes.Length);
        }

        private ushort NextPacketId()
        {
            _packetId++;
            if (_packetId == 0) _packetId = 1;
            return _packetId;
        }

        private MqttPacket ReadPacket()
        {
            int first = _stream.ReadByte();
            if (first < 0) throw new IOException("MQTT stream closed");
            int len = ReadRemainingLength(_stream);
            byte[] body = new byte[len];
            int got = 0;
            while (got < len)
            {
                int n = _stream.Read(body, got, len - got);
                if (n <= 0) throw new IOException("MQTT stream closed");
                got += n;
            }
            return new MqttPacket { Type = (first >> 4) & 0x0F, Body = body };
        }

        private static void WriteRemainingLength(Stream stream, int length)
        {
            do
            {
                int encoded = length % 128;
                length /= 128;
                if (length > 0) encoded |= 128;
                stream.WriteByte((byte)encoded);
            }
            while (length > 0);
        }

        private static int ReadRemainingLength(Stream stream)
        {
            int multiplier = 1;
            int value = 0;
            int encoded;
            do
            {
                encoded = stream.ReadByte();
                if (encoded < 0) throw new IOException("MQTT stream closed");
                value += (encoded & 127) * multiplier;
                multiplier *= 128;
                if (multiplier > 128 * 128 * 128) throw new IOException("MQTT remaining length invalid");
            }
            while ((encoded & 128) != 0);
            return value;
        }

        private sealed class MqttPacket
        {
            public int Type;
            public byte[] Body;
        }
    }
}
