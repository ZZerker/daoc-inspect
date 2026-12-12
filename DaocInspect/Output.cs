using System;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DaocInspect
{
    internal static class Output
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static void Json(object value)
        {
            Console.Out.WriteLine(Serialize(value));
        }

        public static string Serialize(object value)
        {
            return JsonSerializer.Serialize(value, JsonOptions);
        }

        public static string Timestamp(uint seconds)
        {
            return seconds == 0 ? "" : DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.ToString("yyyy-MM-dd HH:mm");
        }

        public static string Color(float red, float green, float blue)
        {
            return $"{red:F2},{green:F2},{blue:F2}";
        }

        public static string Hex(byte[] data, int max)
        {
            var builder = new StringBuilder();
            var length = Math.Min(data.Length, max);
            for (var offset = 0; offset < length; offset += 16)
            {
                builder.Append(offset.ToString("X8")).Append("  ");
                var ascii = new StringBuilder();
                for (var i = 0; i < 16; i++)
                {
                    if (offset + i < length)
                    {
                        var value = data[offset + i];
                        builder.Append(value.ToString("X2")).Append(' ');
                        ascii.Append(value is >= 32 and < 127 ? (char)value : '.');
                    }
                    else
                    {
                        builder.Append("   ");
                    }
                }
                builder.Append(' ').Append(ascii).AppendLine();
            }
            if (data.Length > length)
            {
                builder.AppendLine($"... {data.Length - length} more bytes (--max)");
            }
            return builder.ToString();
        }

        /// <summary>
        /// Binary when a NUL byte shows up in the first 8 KB
        /// </summary>
        public static bool IsBinary(byte[] data)
        {
            return Array.IndexOf<byte>(data, 0, 0, Math.Min(data.Length, 8192)) >= 0;
        }
    }
}
