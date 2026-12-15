using System.Text.Json;
using System.Text.Json.Serialization;
using CloudBackup.Domain.Enums;

namespace CloudBackup.Infrastructure.Serialization;

/// <summary>
/// Lê a frequência nova e o valor antigo <c>Custom</c> dos arquivos já gravados.
/// </summary>
internal sealed class ScheduleFrequencyJsonConverter : JsonConverter<ScheduleFrequency>
{
    /// <inheritdoc />
    public override ScheduleFrequency Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            var number = reader.GetInt32();
            if (number == 2)
                return ScheduleFrequency.CustomCron;

            if (Enum.IsDefined(typeof(ScheduleFrequency), number))
                return (ScheduleFrequency)number;

            throw new JsonException($"A frequência {number} não é suportada.");
        }

        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("A frequência do agendamento precisa ser um texto.");

        var text = reader.GetString();
        if (text is not null
            && (text.Equals("Custom", StringComparison.OrdinalIgnoreCase)
                || text.Equals("CustomCron", StringComparison.OrdinalIgnoreCase)))
        {
            return ScheduleFrequency.CustomCron;
        }

        if (Enum.TryParse<ScheduleFrequency>(text, ignoreCase: true, out var frequency))
            return frequency;

        throw new JsonException($"A frequência '{text}' não é suportada.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ScheduleFrequency value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}
