using System.Text;
using Tmds.DBus.Protocol;

namespace GPDControl.Desktop.Services;

/// <summary>
/// Minimal StatusNotifierItem + com.canonical.dbusmenu service used by the
/// lightweight tray host. Kept independent of Avalonia so the tray process
/// never loads the GPU/render stack.
/// </summary>
internal sealed class TrayDbusService : IDisposable
{
    private const int ToggleItemId = 1;
    private const int SeparatorItemId = 2;
    private const int QuitItemId = 3;

    private static readonly ReadOnlyMemory<byte> SniXml = Encoding.UTF8.GetBytes(
        """
        <interface name="org.kde.StatusNotifierItem">
          <property name="Category" type="s" access="read"/>
          <property name="Id" type="s" access="read"/>
          <property name="Title" type="s" access="read"/>
          <property name="Status" type="s" access="read"/>
          <property name="WindowId" type="i" access="read"/>
          <property name="IconThemePath" type="s" access="read"/>
          <property name="Menu" type="o" access="read"/>
          <property name="ItemIsMenu" type="b" access="read"/>
          <property name="IconName" type="s" access="read"/>
          <property name="OverlayIconName" type="s" access="read"/>
          <property name="AttentionIconName" type="s" access="read"/>
          <property name="AttentionMovieName" type="s" access="read"/>
          <method name="ContextMenu">
            <arg name="x" type="i" direction="in"/>
            <arg name="y" type="i" direction="in"/>
          </method>
          <method name="Activate">
            <arg name="x" type="i" direction="in"/>
            <arg name="y" type="i" direction="in"/>
          </method>
          <method name="ProvideXdgActivationToken">
            <arg name="token" type="s" direction="in"/>
          </method>
          <method name="SecondaryActivate">
            <arg name="x" type="i" direction="in"/>
            <arg name="y" type="i" direction="in"/>
          </method>
          <method name="Scroll">
            <arg name="delta" type="i" direction="in"/>
            <arg name="orientation" type="s" direction="in"/>
          </method>
          <signal name="NewTitle"/>
          <signal name="NewIcon"/>
          <signal name="NewAttentionIcon"/>
          <signal name="NewOverlayIcon"/>
          <signal name="NewToolTip"/>
          <signal name="NewStatus">
            <arg name="status" type="s"/>
          </signal>
        </interface>
        """);

    private static readonly ReadOnlyMemory<byte> MenuXml = Encoding.UTF8.GetBytes(
        """
        <interface name="com.canonical.dbusmenu">
          <property name="Version" type="u" access="read"/>
          <property name="TextDirection" type="s" access="read"/>
          <property name="Status" type="s" access="read"/>
          <property name="IconThemePath" type="as" access="read"/>
          <method name="GetLayout">
            <arg type="i" name="parentId" direction="in"/>
            <arg type="i" name="recursionDepth" direction="in"/>
            <arg type="as" name="propertyNames" direction="in"/>
            <arg type="u" name="revision" direction="out"/>
            <arg type="(ia{sv}av)" name="layout" direction="out"/>
          </method>
          <method name="GetGroupProperties">
            <arg type="ai" name="ids" direction="in"/>
            <arg type="as" name="propertyNames" direction="in"/>
            <arg type="a(ia{sv})" name="properties" direction="out"/>
          </method>
          <method name="GetProperty">
            <arg type="i" name="id" direction="in"/>
            <arg type="s" name="name" direction="in"/>
            <arg type="v" name="value" direction="out"/>
          </method>
          <method name="Event">
            <arg type="i" name="id" direction="in"/>
            <arg type="s" name="eventId" direction="in"/>
            <arg type="v" name="data" direction="in"/>
            <arg type="u" name="timestamp" direction="in"/>
          </method>
          <method name="EventGroup">
            <arg type="a(isvu)" name="events" direction="in"/>
            <arg type="ai" name="idErrors" direction="out"/>
          </method>
          <method name="AboutToShow">
            <arg type="i" name="id" direction="in"/>
            <arg type="b" name="needUpdate" direction="out"/>
          </method>
          <method name="AboutToShowGroup">
            <arg type="ai" name="ids" direction="in"/>
            <arg type="ai" name="updatesNeeded" direction="out"/>
            <arg type="ai" name="idErrors" direction="out"/>
          </method>
          <signal name="ItemsPropertiesUpdated">
            <arg type="a(ia{sv})" name="updatedProps"/>
            <arg type="a(ias)" name="removedProps"/>
          </signal>
          <signal name="LayoutUpdated">
            <arg type="u" name="revision"/>
            <arg type="i" name="parent"/>
          </signal>
          <signal name="ItemActivationRequested">
            <arg type="i" name="id"/>
            <arg type="u" name="timestamp"/>
          </signal>
        </interface>
        """);

    private readonly TrayHost _host;
    private readonly string _serviceName;
    private DBusConnection? _connection;
    private uint _revision = 1;
    private string _lastLabels = "";
    private bool _disposed;

    public TrayDbusService(TrayHost host, string serviceName)
    {
        _host = host;
        _serviceName = serviceName;
        AppStrings.Current.RefreshFromPreferences();
        _lastLabels = Labels();
    }

    public async Task ConnectAsync()
    {
        var connection = new DBusConnection(DBusAddress.Session ?? throw new InvalidOperationException("No session bus"));
        await connection.ConnectAsync();
        _connection = connection;

        connection.AddMethodHandler(new SniHandler(this));
        connection.AddMethodHandler(new MenuHandler(this));

        var acquired = await connection.TryRequestNameAsync(_serviceName, RequestNameOptions.None);
        var registeredName = acquired ? _serviceName : (connection.UniqueName ?? _serviceName);

        var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            "org.kde.StatusNotifierWatcher",
            "/StatusNotifierWatcher",
            "org.kde.StatusNotifierWatcher",
            "RegisterStatusNotifierItem",
            "s",
            MessageFlags.None);
        writer.WriteString(registeredName);
        try
        {
            await connection.CallMethodAsync(writer.CreateMessage());
        }
        catch
        {
            // The watcher is normally provided by the desktop tray extension.
        }
    }

    public void OnMenuChanged()
    {
        lock (this)
        {
            if (_disposed) return;
            _revision++;
            EmitLayoutUpdated();
        }
    }

    public void Dispose()
    {
        lock (this)
        {
            if (_disposed) return;
            _disposed = true;
        }
        try { _connection?.Dispose(); } catch { }
        _connection = null;
    }

    private string Labels()
        => AppStrings.Current.TrayShowWindow + "\n" + AppStrings.Current.TrayHideWindow + "\n" + AppStrings.Current.TrayExit;

    private bool RefreshLanguage()
    {
        AppStrings.Current.RefreshFromPreferences();
        var labels = Labels();
        if (labels == _lastLabels) return false;
        _lastLabels = labels;
        _revision++;
        return true;
    }

    private void EmitLayoutUpdated()
    {
        if (_connection is null) return;
        try
        {
            var writer = _connection.GetMessageWriter();
            writer.WriteSignalHeader(null!, "/MenuBar", "com.canonical.dbusmenu", "LayoutUpdated", "ui");
            writer.WriteUInt32(_revision);
            writer.WriteInt32(0);
            _connection.TrySendMessage(writer.CreateMessage());
        }
        catch
        {
            // Signal delivery is best-effort.
        }
    }

    private static bool TryGetSniProperty(string name, out VariantValue value)
    {
        value = name switch
        {
            "Category" => VariantValue.String("ApplicationStatus"),
            "Id" => VariantValue.String("gpd-control-center"),
            "Title" => VariantValue.String("GPD Control Center"),
            "Status" => VariantValue.String("Active"),
            "WindowId" => VariantValue.Int32(0),
            "IconThemePath" => VariantValue.String(""),
            "Menu" => VariantValue.ObjectPath(new ObjectPath("/MenuBar")),
            "ItemIsMenu" => VariantValue.Bool(false),
            "IconName" => VariantValue.String("gpd-control-center"),
            "OverlayIconName" => VariantValue.String(""),
            "AttentionIconName" => VariantValue.String(""),
            "AttentionMovieName" => VariantValue.String(""),
            _ => default
        };
        return name is "Category" or "Id" or "Title" or "Status" or "WindowId" or
            "IconThemePath" or "Menu" or "ItemIsMenu" or "IconName" or
            "OverlayIconName" or "AttentionIconName" or "AttentionMovieName";
    }

    private static Dictionary<string, VariantValue> SniProperties()
    {
        var dict = new Dictionary<string, VariantValue>();
        foreach (var name in new[]
                 {
                     "Category", "Id", "Title", "Status", "WindowId", "IconThemePath",
                     "Menu", "ItemIsMenu", "IconName", "OverlayIconName",
                     "AttentionIconName", "AttentionMovieName"
                 })
        {
            if (TryGetSniProperty(name, out var value)) dict[name] = value;
        }
        return dict;
    }

    private static bool TryGetMenuProperty(string name, out VariantValue value)
    {
        value = name switch
        {
            "Version" => VariantValue.UInt32(4),
            "TextDirection" => VariantValue.String("ltr"),
            "Status" => VariantValue.String("normal"),
            "IconThemePath" => VariantValue.Array(Array.Empty<string>()),
            _ => default
        };
        return name is "Version" or "TextDirection" or "Status" or "IconThemePath";
    }

    private static Dictionary<string, VariantValue> MenuProperties()
    {
        var dict = new Dictionary<string, VariantValue>();
        foreach (var name in new[] { "Version", "TextDirection", "Status", "IconThemePath" })
        {
            if (TryGetMenuProperty(name, out var value)) dict[name] = value;
        }
        return dict;
    }

    private Dictionary<string, VariantValue> ItemProperties(int id)
    {
        if (id == ToggleItemId)
        {
            var label = _host.HasWindow ? AppStrings.Current.TrayHideWindow : AppStrings.Current.TrayShowWindow;
            return new Dictionary<string, VariantValue>
            {
                ["label"] = VariantValue.String(label),
                ["visible"] = VariantValue.Bool(true),
                ["enabled"] = VariantValue.Bool(true),
                ["type"] = VariantValue.String("standard")
            };
        }
        if (id == SeparatorItemId)
        {
            return new Dictionary<string, VariantValue>
            {
                ["type"] = VariantValue.String("separator"),
                ["visible"] = VariantValue.Bool(true),
                ["enabled"] = VariantValue.Bool(true)
            };
        }
        if (id == QuitItemId)
        {
            return new Dictionary<string, VariantValue>
            {
                ["label"] = VariantValue.String(AppStrings.Current.TrayExit),
                ["visible"] = VariantValue.Bool(true),
                ["enabled"] = VariantValue.Bool(true),
                ["type"] = VariantValue.String("standard")
            };
        }
        return new Dictionary<string, VariantValue>();
    }

    private static VariantValue DictVariant(Dictionary<string, VariantValue> props)
    {
        var dict = new Dict<string, VariantValue>();
        foreach (var kv in props) dict.Add(kv.Key, kv.Value);
        return dict.AsVariantValue();
    }

    private static void WriteNode(ref MessageWriter writer, int id,
        Dictionary<string, VariantValue> props, IReadOnlyList<int>? children, TrayDbusService service)
    {
        writer.WriteStructureStart();
        writer.WriteInt32(id);
        writer.WriteDictionary(props);
        var arr = writer.WriteArrayStart(DBusType.Variant);
        if (children is not null)
        {
            foreach (var childId in children)
            {
                var childProps = service.ItemProperties(childId);
                var node = VariantValue.Struct(
                    VariantValue.Int32(childId),
                    DictVariant(childProps),
                    VariantValue.ArrayOfVariant(Array.Empty<VariantValue>()));
                writer.WriteVariant(node);
            }
        }
        writer.WriteArrayEnd(arr);
    }

    private static void ReplyEmpty(MethodContext context)
    {
        var writer = context.CreateReplyWriter("");
        context.Reply(writer.CreateMessage());
    }

    private sealed class SniHandler : IPathMethodHandler
    {
        private readonly TrayDbusService _service;

        public SniHandler(TrayDbusService service) => _service = service;

        public string Path => "/StatusNotifierItem";
        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            try
            {
                return HandleCore(context);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"tray sni handler error: {ex}");
                if (!context.ReplySent)
                    context.ReplyError("org.freedesktop.DBus.Error.Failed", ex.Message);
                return ValueTask.CompletedTask;
            }
        }

        private ValueTask HandleCore(MethodContext context)
        {
            if (context.IsDBusIntrospectRequest)
            {
                context.ReplyIntrospectXml(
                    new ReadOnlyMemory<byte>[]
                    {
                        SniXml,
                        IntrospectionXml.DBusProperties,
                        IntrospectionXml.DBusPeer
                    },
                    Array.Empty<string>());
                return ValueTask.CompletedTask;
            }

            var iface = context.Request.InterfaceAsString ?? "";
            var member = context.Request.MemberAsString ?? "";

            if (iface == "org.freedesktop.DBus.Properties")
            {
                HandleProperties(context, member);
                return ValueTask.CompletedTask;
            }

            if (iface == "org.kde.StatusNotifierItem")
            {
                switch (member)
                {
                    case "Activate":
                        _service._host.ToggleWindow();
                        ReplyEmpty(context);
                        return ValueTask.CompletedTask;
                    case "SecondaryActivate":
                    case "ContextMenu":
                    case "ProvideXdgActivationToken":
                    case "Scroll":
                        ReplyEmpty(context);
                        return ValueTask.CompletedTask;
                }
            }

            context.ReplyUnknownMethodError();
            return ValueTask.CompletedTask;
        }

        private void HandleProperties(MethodContext context, string member)
        {
            var reader = context.Request.GetBodyReader();
            switch (member)
            {
                case "GetAll":
                {
                    var iface = reader.ReadString();
                    if (iface != "org.kde.StatusNotifierItem")
                    {
                        context.ReplyError("org.freedesktop.DBus.Error.UnknownInterface", "Unknown interface");
                        return;
                    }
                    var writer = context.CreateReplyWriter("a{sv}");
                    writer.WriteDictionary(SniProperties());
                    context.Reply(writer.CreateMessage());
                    return;
                }
                case "Get":
                {
                    var iface = reader.ReadString();
                    var name = reader.ReadString();
                    if (iface != "org.kde.StatusNotifierItem" || !TryGetSniProperty(name, out var value))
                    {
                        context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "Unknown property");
                        return;
                    }
                    var writer = context.CreateReplyWriter("v");
                    writer.WriteVariant(value);
                    context.Reply(writer.CreateMessage());
                    return;
                }
                case "Set":
                    context.ReplyError("org.freedesktop.DBus.Error.PropertyReadOnly", "Read-only property");
                    return;
                default:
                    context.ReplyUnknownMethodError();
                    return;
            }
        }
    }

    private sealed class MenuHandler : IPathMethodHandler
    {
        private readonly TrayDbusService _service;

        public MenuHandler(TrayDbusService service) => _service = service;

        public string Path => "/MenuBar";
        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            try
            {
                return HandleCore(context);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"tray menu handler error: {ex}");
                if (!context.ReplySent)
                    context.ReplyError("org.freedesktop.DBus.Error.Failed", ex.Message);
                return ValueTask.CompletedTask;
            }
        }

        private ValueTask HandleCore(MethodContext context)
        {
            if (context.IsDBusIntrospectRequest)
            {
                context.ReplyIntrospectXml(
                    new ReadOnlyMemory<byte>[]
                    {
                        MenuXml,
                        IntrospectionXml.DBusProperties,
                        IntrospectionXml.DBusPeer
                    },
                    Array.Empty<string>());
                return ValueTask.CompletedTask;
            }

            var iface = context.Request.InterfaceAsString ?? "";
            var member = context.Request.MemberAsString ?? "";

            if (iface == "org.freedesktop.DBus.Properties")
            {
                HandleProperties(context, member);
                return ValueTask.CompletedTask;
            }

            if (iface != "com.canonical.dbusmenu")
            {
                context.ReplyUnknownMethodError();
                return ValueTask.CompletedTask;
            }

            var reader = context.Request.GetBodyReader();
            switch (member)
            {
                case "GetLayout":
                    HandleGetLayout(context, reader);
                    return ValueTask.CompletedTask;
                case "GetGroupProperties":
                    HandleGetGroupProperties(context, reader);
                    return ValueTask.CompletedTask;
                case "GetProperty":
                    HandleGetProperty(context, reader);
                    return ValueTask.CompletedTask;
                case "Event":
                    HandleEvent(context, reader);
                    return ValueTask.CompletedTask;
                case "EventGroup":
                {
                    var writer = context.CreateReplyWriter("ai");
                    writer.WriteArray(Array.Empty<int>());
                    context.Reply(writer.CreateMessage());
                    return ValueTask.CompletedTask;
                }
                case "AboutToShow":
                {
                    _ = reader.ReadInt32();
                    var changed = _service.RefreshLanguage();
                    var writer = context.CreateReplyWriter("b");
                    writer.WriteBool(changed);
                    context.Reply(writer.CreateMessage());
                    return ValueTask.CompletedTask;
                }
                case "AboutToShowGroup":
                {
                    var writer = context.CreateReplyWriter("aiai");
                    writer.WriteArray(Array.Empty<int>());
                    writer.WriteArray(Array.Empty<int>());
                    context.Reply(writer.CreateMessage());
                    return ValueTask.CompletedTask;
                }
                default:
                    context.ReplyUnknownMethodError();
                    return ValueTask.CompletedTask;
            }
        }

        private void HandleProperties(MethodContext context, string member)
        {
            var reader = context.Request.GetBodyReader();
            switch (member)
            {
                case "GetAll":
                {
                    var iface = reader.ReadString();
                    if (iface != "com.canonical.dbusmenu")
                    {
                        context.ReplyError("org.freedesktop.DBus.Error.UnknownInterface", "Unknown interface");
                        return;
                    }
                    var writer = context.CreateReplyWriter("a{sv}");
                    writer.WriteDictionary(MenuProperties());
                    context.Reply(writer.CreateMessage());
                    return;
                }
                case "Get":
                {
                    var iface = reader.ReadString();
                    var name = reader.ReadString();
                    if (iface != "com.canonical.dbusmenu" || !TryGetMenuProperty(name, out var value))
                    {
                        context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "Unknown property");
                        return;
                    }
                    var writer = context.CreateReplyWriter("v");
                    writer.WriteVariant(value);
                    context.Reply(writer.CreateMessage());
                    return;
                }
                case "Set":
                    context.ReplyError("org.freedesktop.DBus.Error.PropertyReadOnly", "Read-only property");
                    return;
                default:
                    context.ReplyUnknownMethodError();
                    return;
            }
        }

        private void HandleGetLayout(MethodContext context, Reader reader)
        {
            var parentId = reader.ReadInt32();
            var recursionDepth = reader.ReadInt32();
            _ = reader.ReadArrayOfString();
            _service.RefreshLanguage();

            var writer = context.CreateReplyWriter("u(ia{sv}av)");
            writer.WriteUInt32(_service._revision);
            if (parentId == 0)
            {
                IReadOnlyList<int>? children = recursionDepth == 0
                    ? null
                    : new[] { ToggleItemId, SeparatorItemId, QuitItemId };
                WriteNode(ref writer, 0, new Dictionary<string, VariantValue>(), children, _service);
            }
            else
            {
                WriteNode(ref writer, parentId, _service.ItemProperties(parentId), null, _service);
            }
            context.Reply(writer.CreateMessage());
        }

        private void HandleGetGroupProperties(MethodContext context, Reader reader)
        {
            var ids = reader.ReadArrayOfInt32();
            _ = reader.ReadArrayOfString();
            _service.RefreshLanguage();

            var requested = ids.Length > 0 ? ids : new[] { 0, ToggleItemId, SeparatorItemId, QuitItemId };
            var writer = context.CreateReplyWriter("a(ia{sv})");
            var arr = writer.WriteArrayStart(DBusType.Struct);
            foreach (var id in requested)
            {
                writer.WriteStructureStart();
                writer.WriteInt32(id);
                writer.WriteDictionary(_service.ItemProperties(id));
            }
            writer.WriteArrayEnd(arr);
            context.Reply(writer.CreateMessage());
        }

        private void HandleGetProperty(MethodContext context, Reader reader)
        {
            var id = reader.ReadInt32();
            var name = reader.ReadString();
            _service.RefreshLanguage();
            var props = _service.ItemProperties(id);
            if (!props.TryGetValue(name, out var value))
            {
                context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "Unknown property");
                return;
            }
            var writer = context.CreateReplyWriter("v");
            writer.WriteVariant(value);
            context.Reply(writer.CreateMessage());
        }

        private void HandleEvent(MethodContext context, Reader reader)
        {
            var id = reader.ReadInt32();
            var eventId = reader.ReadString();
            _ = reader.ReadVariantValue();
            _ = reader.ReadUInt32();

            if (eventId == "clicked")
            {
                if (id == ToggleItemId) _service._host.ToggleWindow();
                else if (id == QuitItemId) _service._host.RequestQuit();
            }
            ReplyEmpty(context);
        }
    }
}
