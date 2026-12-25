using CommunityToolkit.Mvvm.Messaging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Skua.Core.Flash;
using Skua.Core.Interfaces;
using Skua.Core.Messaging;
using Skua.Core.Utils;
using System.Collections.Concurrent;
using System.Dynamic;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using System.Xml.Linq;

namespace Skua.App.Linux;

/// <summary>
/// Talks to skua.swf running in Ruffle inside the browser page, over a WebSocket.
/// </summary>
/// <remarks>
/// Calls: <c>{"id":1,"f":"name","a":[args]}</c>, answered by <c>{"id":1,"r":result}</c> or <c>{"id":1,"e":"error"}</c>.
/// Calls made by the SWF arrive as <c>{"ev":"name","a":"argument text"}</c>.
/// </remarks>
public sealed class RuffleFlash : IFlashUtil
{
    // Ruffle doesn't answer while it loads a map, which can take a while on a slow machine.
    private static readonly TimeSpan _callTimeout = TimeSpan.FromSeconds(60);

    // Strings are matched too, so that text inside them is skipped.
    private static readonly Regex _wholeNumbers = new(@"""(?>[^""\\]|\\.)*""|(-?\d+)\.0(?![\d.eE])", RegexOptions.Compiled | RegexOptions.Singleline);

    private readonly IMessenger _messenger;
    private readonly Lazy<IScriptManager> _manager;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JToken?>> _pending = new();
    private readonly BlockingCollection<(string Name, string Argument)> _events = new();
    private volatile Channel<byte[]>? _outgoing;
    private int _lastId;

    public event FlashCallHandler? FlashCall;

    public RuffleFlash(IMessenger messenger, Lazy<IScriptManager> manager)
    {
        _messenger = messenger;
        _manager = manager;
    }

    /// <summary>
    /// Starts delivering calls made by the SWF.
    /// </summary>
    /// <remarks>They get their own thread because handlers call back into the SWF and wait for the answer.</remarks>
    public void InitializeFlash()
    {
        new Thread(() =>
        {
            foreach ((string name, string argument) in _events.GetConsumingEnumerable())
            {
                try
                {
                    FlashCall?.Invoke(name, argument);
                }
                catch (Exception e)
                {
                    _messenger.Send<FlashErrorMessage>(new(e, name, argument));
                }
            }
        })
        { Name = "Flash Events", IsBackground = true }.Start();
    }

    /// <summary>
    /// Serves one page connection until it closes. A new connection replaces the previous one.
    /// </summary>
    public async Task RunAsync(WebSocket socket, CancellationToken token)
    {
        Channel<byte[]> outgoing = Channel.CreateUnbounded<byte[]>(new() { SingleReader = true });
        _outgoing = outgoing;
        Task sending = SendAsync(socket, outgoing.Reader, token);
        try
        {
            using MemoryStream message = new();
            byte[] buffer = new byte[64 * 1024];
            while (true)
            {
                ValueWebSocketReceiveResult part = await socket.ReceiveAsync(buffer.AsMemory(), token);
                if (part.MessageType == WebSocketMessageType.Close)
                    break;
                message.Write(buffer, 0, part.Count);
                if (!part.EndOfMessage)
                    continue;
                Receive(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                message.SetLength(0);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The page was closed or reloaded.
        }
        finally
        {
            Interlocked.CompareExchange(ref _outgoing, null, outgoing);
            outgoing.Writer.Complete();
            foreach (int id in _pending.Keys)
            {
                if (_pending.TryRemove(id, out TaskCompletionSource<JToken?>? call))
                    call.TrySetException(new IOException("The game page was closed."));
            }
            await sending;
        }
    }

    private static async Task SendAsync(WebSocket socket, ChannelReader<byte[]> messages, CancellationToken token)
    {
        try
        {
            await foreach (byte[] message in messages.ReadAllAsync(token))
                await socket.SendAsync(message, WebSocketMessageType.Text, true, token);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
            // The receiving side sees the same failure and cleans up.
        }
    }

    private void Receive(string json)
    {
        // Results are game data: keep date-like strings as they are.
        using JsonTextReader reader = new(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        JObject message = JObject.Load(reader);
        if (message["ev"] is JToken name)
        {
            _events.Add(((string)name!, FixWholeNumbers((string?)message["a"] ?? string.Empty)));
            return;
        }
        if (!_pending.TryRemove((int)message["id"]!, out TaskCompletionSource<JToken?>? call))
            return;
        if (message["e"] is JToken error)
            call.TrySetException(new InvalidOperationException((string?)error));
        else
            call.TrySetResult(message["r"]);
    }

    public string? Call(string function, params object[] args)
    {
        return Call<string>(function, args);
    }

    public T? Call<T>(string function, params object[] args)
    {
        try
        {
            if (Call(function, typeof(T), args) is T result)
                return result;
        }
        catch
        {
            // Same contract as the Flash client: failed calls give the default value.
        }
        return (T?)DefaultProvider.GetDefault<T>(typeof(T));
    }

    public object? Call(string function, Type type, params object[] args)
    {
        CancellationToken scriptToken = default;
        if (Thread.CurrentThread.Name == "Script Thread")
        {
            scriptToken = _manager.Value.ScriptCTS?.Token ?? default;
            scriptToken.ThrowIfCancellationRequested();
        }

        // Skua polls the game all the time, so not having a page yet isn't worth an error each time.
        if (_outgoing is not Channel<byte[]> outgoing)
            return null;

        // With auto correct, skua.swf stores world.areaUsers in an Array. The game made it a Vector,
        // so that throws and the player never moves.
        if (function == "jumpCorrectRoom" && args.Length > 2)
            args[2] = false;

        int id = Interlocked.Increment(ref _lastId);
        try
        {
            TaskCompletionSource<JToken?> call = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = call;
            if (!outgoing.Writer.TryWrite(Serialize(id, function, args)))
                throw new IOException("The game page was closed.");
            if (!call.Task.Wait((int)_callTimeout.TotalMilliseconds, scriptToken))
                throw new TimeoutException($"No answer from the game within {_callTimeout.TotalSeconds} seconds.");
            return FromFlash(call.Task.GetAwaiter().GetResult(), type);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _messenger.Send<FlashErrorMessage>(new(e is AggregateException a ? a.GetBaseException() : e, function, args));
            return null;
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private static byte[] Serialize(int id, string function, object[] args)
    {
        JObject message = new()
        {
            ["id"] = id,
            ["f"] = function,
            ["a"] = new JArray(args.Select(ToFlash))
        };
        return Encoding.UTF8.GetBytes(message.ToString(Formatting.None));
    }

    /// <summary>
    /// Follows the conversions of the Flash client: anything it doesn't know is passed as text.
    /// </summary>
    private static JToken ToFlash(object? value)
    {
        return value switch
        {
            null => JValue.CreateNull(),
            bool or int or long or float or double => new JValue(value),
            ExpandoObject o => new JObject(o.Select(p => new JProperty(p.Key, ToFlash(p.Value)))),
            Array a => new JArray(a.Cast<object?>().Select(ToFlash)),
            _ => new JValue(Convert.ToString(value, CultureInfo.InvariantCulture))
        };
    }

    /// <summary>
    /// Ruffle's JSON.stringify writes large whole numbers as <c>1538887388.0</c>, Flash Player as <c>1538887388</c>.
    /// The former can't be read into an integer, which would lose the whole object.
    /// </summary>
    private static string FixWholeNumbers(string text)
    {
        if (text.Length == 0 || !(text[0] is '{' or '[' or '-' || char.IsAsciiDigit(text[0])) || !text.Contains(".0", StringComparison.Ordinal))
            return text;
        return _wholeNumbers.Replace(text, m => m.Groups[1].Success ? m.Groups[1].Value : m.Value);
    }

    private static object? FromFlash(JToken? value, Type type)
    {
        if (value is null || value.Type is JTokenType.Null or JTokenType.Undefined)
            return null;
        string text = value.Type switch
        {
            // Flash Player answers in XML, and scripts are written against the escaped text
            // (e.g. an item called "Nuts &amp; Bolts").
            JTokenType.String => new XText(FixWholeNumbers((string)value!)).ToString(),
            JTokenType.Boolean => (bool)value ? "true" : "false",
            _ => value.ToString(Formatting.None)
        };
        return text.Length == 0 ? null : Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
    }

    public object FromFlashXml(XElement el)
    {
        switch (el.Name.LocalName)
        {
            case "number":
                return int.TryParse(el.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i
                    : float.TryParse(el.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0;

            case "true":
                return true;

            case "false":
                return false;

            case "null":
                return null!;

            case "array":
                return el.Elements().Select(FromFlashXml).ToArray();

            case "object":
                IDictionary<string, object?> o = new ExpandoObject();
                foreach (XElement property in el.Elements())
                    o[property.Attribute("id")!.Value] = FromFlashXml(property.Elements().First());
                return o;

            default:
                return el.Value;
        }
    }

    public IFlashObject<T> CreateFlashObject<T>(string path)
    {
        return new FlashObject<T>(Call<int>("lnkCreate", path), this);
    }

    public void Dispose()
    {
        _events.CompleteAdding();
    }
}
