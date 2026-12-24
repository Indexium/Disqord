using System.Text;
using Disqord.Gateway.Api.Models;
using Disqord.Models;
using Disqord.Serialization.Json;
using Disqord.Serialization.Json.Default;

namespace Disqord.Tests.Serialization;

/// <summary>
///     Covers JSON nodes sliced out of a visible UTF-8 buffer, which is how gateway payloads are read.
/// </summary>
[TestFixture]
public class RawJsonNodeTests
{
    private readonly DefaultJsonSerializer _serializer = new();

    private T DeserializeRaw<T>(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        using var stream = new MemoryStream(bytes, 0, bytes.Length, writable: true, publiclyVisible: true);
        var result = _serializer.Deserialize<T>(stream)!;

        // The gateway reuses its receive buffer, so nodes must not depend on it.
        Array.Fill(bytes, (byte) '#');
        return result;
    }

    private T DeserializeDispatch<T>(string json)
        where T : class
        => DeserializeRaw<GatewayPayloadJsonModel>($$"""{"op":0,"s":1,"t":"TEST","d":{{json}}}""").D!.ToType<T>()!;

    private ApplicationCommandInteractionDataOptionJsonModel[] DeserializeOptions(int interactionType, string options)
    {
        var interaction = DeserializeDispatch<InteractionJsonModel>(
            $$"""
              {"version":1,"type":{{interactionType}},"token":"token","id":"1","application_id":"2","channel_id":"3",
               "data":{"type":1,"name":"wishlist","id":"4","options":{{options}}},"locale":"en-US"}
              """);

        return ((ApplicationCommandInteractionDataJsonModel) interaction.Data.Value).Options.Value;
    }

    [TestCase(2)]
    [TestCase(4)]
    public void InteractionOptions_KeepTheirOwnValues(int interactionType)
    {
        var options = DeserializeOptions(interactionType,
            """
            [{"type":3,"name":"text","value":"Rem \"é\" [x]","focused":true}, {"type":3,"name":"empty","value":""},
             {"type":4,"name":"integer","value": -42}, {"type":5,"name":"boolean","value":false},
             {"type":10,"name":"number","value":1.5}, {"type":6,"name":"user","value":"105387102568501248"}]
            """);

        Assert.Multiple(() =>
        {
            Assert.That(options.Select(x => x.Value.Value.Type), Is.EqualTo(new[]
            {
                JsonValueType.String, JsonValueType.String, JsonValueType.Number,
                JsonValueType.False, JsonValueType.Number, JsonValueType.String
            }));
            Assert.That(options[0].Value.Value.ToType<string>(), Is.EqualTo("Rem \"é\" [x]"));
            Assert.That(options[1].Value.Value.ToType<string>(), Is.Empty);
            Assert.That(options[2].Value.Value.ToType<long>(), Is.EqualTo(-42));
            Assert.That(options[3].Value.Value.ToType<bool>(), Is.False);
            Assert.That(options[4].Value.Value.ToType<double>(), Is.EqualTo(1.5));
            Assert.That(options[5].Value.Value.ToType<string>(), Is.EqualTo("105387102568501248"));
        });
    }

    [Test]
    public void InteractionOptions_InSubcommand_KeepTheirOwnValues()
    {
        var options = DeserializeOptions(4,
            """[{"type":2,"name":"group","options":[{"type":1,"name":"sub","options":[{"type":3,"name":"text","value":"Rem"}]}]}]""");

        var value = options[0].Options.Value[0].Options.Value[0].Value.Value;
        Assert.That(value.Type, Is.EqualTo(JsonValueType.String));
        Assert.That(value.ToType<string>(), Is.EqualTo("Rem"));
    }

    [Test]
    public void AuditLogChanges_KeepTheirOwnValues()
    {
        var change = DeserializeDispatch<AuditLogEntryJsonModel>(
            """
            {"id":"1","target_id":"2","user_id":"3","action_type":25,
             "changes":[{"key":"$add","old_value":"before","new_value":[{"id":"9","name":"Role"}]}]}
            """).Changes.Value[0];

        Assert.That(change.OldValue.Value.ToType<string>(), Is.EqualTo("before"));
        Assert.That(change.NewValue.Value.ToJsonString(JsonFormatting.None), Is.EqualTo("""[{"id":"9","name":"Role"}]"""));
    }
}
