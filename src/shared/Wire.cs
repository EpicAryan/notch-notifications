using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Text;

namespace SessionNotifier
{
    /// The message format on the pipe: the number of fields, then each name and value as a length and UTF-8 text.
    /// The helper sends the length of the whole message first. The notch answers with a single byte.
    static class Wire
    {
        public const int MaxBytes = 256 * 1024;
        public const byte Allow = (byte)'A', Reject = (byte)'R', RanOutOfTime = (byte)'T';

        /// Every Windows user has a pipe of their own.
        public static string PipeName { get { return "SessionNotifier." + WindowsIdentity.GetCurrent().User.Value; } }

        public static byte[] Pack(IDictionary<string, string> fields)
        {
            var o = new MemoryStream();
            o.Write(BitConverter.GetBytes(fields.Count), 0, 4);
            foreach (var pair in fields)
                foreach (string part in new[] { pair.Key, pair.Value })
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(part);
                    o.Write(BitConverter.GetBytes(bytes.Length), 0, 4);
                    o.Write(bytes, 0, bytes.Length);
                }
            return o.ToArray();
        }

        /// Throws FormatException if the message is damaged in any way.
        public static Dictionary<string, string> Unpack(byte[] body)
        {
            var fields = new Dictionary<string, string>();
            int at = 0, count = Int(body, ref at);
            for (int i = 0; i < count; i++)
            {
                string name = Part(body, ref at);
                if (fields.ContainsKey(name)) throw new FormatException("The same field twice");
                fields[name] = Part(body, ref at);
            }
            if (count < 0 || at != body.Length) throw new FormatException("The message has the wrong length");
            return fields;
        }

        static string Part(byte[] body, ref int at)
        {
            int length = Int(body, ref at);
            if (length < 0 || length > body.Length - at) throw new FormatException("A field is longer than the message");
            at += length;
            return Encoding.UTF8.GetString(body, at - length, length);
        }

        static int Int(byte[] body, ref int at)
        {
            if (body.Length - at < 4) throw new FormatException("The message ends too early");
            at += 4;
            return BitConverter.ToInt32(body, at - 4);
        }
    }
}
