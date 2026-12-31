using Drizzle.Common.Exceptions;
using Drizzle.Common.Services;
using System;
using System.Threading.Tasks;
using Tmds.DBus.Protocol;

namespace Drizzle.UI.Avalonia.Services;

/// <summary>
/// Cross-platform location service.<para>
/// Linux: GeoClue2 over D-Bus (system location service, same as GNOME/KDE apps.)</para>
/// Windows: not used, the Windows app is the UWP version.
/// macOS: not supported.
/// </summary>
public class GeolocationService : IGeolocationService
{
    // Must match the installed .desktop file name, the GeoClue agent uses it for the permission prompt.
    private const string DesktopId = "com.rocksdanister.MetioWeather";
    // GeoClue accuracy levels: 1 country, 4 city, 5 neighborhood, 6 street, 8 exact. City is enough for weather.
    private const uint CityAccuracyLevel = 4;
    private static readonly TimeSpan LocationTimeout = TimeSpan.FromSeconds(30);

    private const string GeoClueService = "org.freedesktop.GeoClue2";
    private const string ManagerPath = "/org/freedesktop/GeoClue2/Manager";
    private const string ManagerInterface = "org.freedesktop.GeoClue2.Manager";
    private const string ClientInterface = "org.freedesktop.GeoClue2.Client";
    private const string LocationInterface = "org.freedesktop.GeoClue2.Location";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

    private readonly IResourceService resources;

    public GeolocationService(IResourceService resources)
    {
        this.resources = resources;
    }

    public async Task<GeoLocation> GetLocationAsync()
    {
        if (OperatingSystem.IsLinux())
            return await GetGeoClueLocationAsync();

        throw new PlatformNotSupportedException("Location detection is not supported on this platform.");
    }

    // API Ref: https://www.freedesktop.org/software/geoclue/docs/
    // Uses Tmds.DBus.Protocol, the D-Bus library Avalonia already ships on Linux (Avalonia.FreeDesktop).
    // Errors reuse the location strings shared with Windows (already translated.)
    private async Task<GeoLocation> GetGeoClueLocationAsync()
    {
        try
        {
            // Own connection: GeoClue removes the client when the connection closes.
            using var connection = new DBusConnection(DBusAddress.System
                ?? throw new UnspecifiedException(resources.GetString("StringGeolocationErrorAccessUnspecified")));
            await connection.ConnectAsync();

            var clientPath = await CallAsync<string>(connection, ManagerPath, ManagerInterface, "GetClient",
                (m, _) => m.GetBodyReader().ReadObjectPathAsString());
            await SetPropertyAsync(connection, clientPath, "DesktopId", DesktopId);
            await SetPropertyAsync(connection, clientPath, "RequestedAccuracyLevel", CityAccuracyLevel);

            // LocationUpdated(o old, o new)
            var locationUpdated = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Sender null: signals carry GeoClue's unique bus name, the client path already scopes this to our client.
            using var watcher = await connection.WatchSignalAsync<string>(null, clientPath, ClientInterface, "LocationUpdated",
                (m, _) =>
                {
                    var reader = m.GetBodyReader();
                    reader.ReadObjectPathAsString();
                    return reader.ReadObjectPathAsString();
                },
                (ex, newLocation) =>
                {
                    if (ex is not null)
                        locationUpdated.TrySetException(ex);
                    else
                        locationUpdated.TrySetResult(newLocation);
                },
                readerState: null, emitOnCapturedContext: false, flags: ObserverFlags.None);

            await CallAsync(connection, clientPath, ClientInterface, "Start");
            try
            {
                var locationPath = await locationUpdated.Task.WaitAsync(LocationTimeout);
                return new GeoLocation()
                {
                    Latitude = (float)await GetDoublePropertyAsync(connection, locationPath, "Latitude"),
                    Longitude = (float)await GetDoublePropertyAsync(connection, locationPath, "Longitude")
                };
            }
            finally
            {
                try { await CallAsync(connection, clientPath, ClientInterface, "Stop"); } catch { /* Client is removed when the connection closes anyway. */ }
            }
        }
        catch (DBusErrorReplyException ex) when (ex.ErrorName == "org.freedesktop.DBus.Error.AccessDenied")
        {
            throw new AccessDeniedException(resources.GetString("StringGeolocationErrorAccessDenied"), ex);
        }
        catch (DBusErrorReplyException ex) when (ex.ErrorName == "org.freedesktop.DBus.Error.ServiceUnknown")
        {
            throw new UnspecifiedException(resources.GetString("StringGeolocationErrorAccessUnspecified"), ex);
        }
        catch (DBusConnectFailedException ex)
        {
            throw new UnspecifiedException(resources.GetString("StringGeolocationErrorAccessUnspecified"), ex);
        }
        catch (TimeoutException ex)
        {
            throw new UnspecifiedException(resources.GetString("StringGeolocationErrorAccessUnspecified"), ex);
        }
    }

    // MessageWriter is a ref struct, so messages are built in these non-async helpers.
    private static Task CallAsync(DBusConnection connection, string path, string iface, string member)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: GeoClueService, path: path, @interface: iface, member: member);
        return connection.CallMethodAsync(writer.CreateMessage());
    }

    private static Task<T> CallAsync<T>(DBusConnection connection, string path, string iface, string member, MessageValueReader<T> reader)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: GeoClueService, path: path, @interface: iface, member: member);
        return connection.CallMethodAsync(writer.CreateMessage(), reader);
    }

    private static Task SetPropertyAsync(DBusConnection connection, string path, string property, string value)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: GeoClueService, path: path, @interface: PropertiesInterface, member: "Set", signature: "ssv");
        writer.WriteString(ClientInterface);
        writer.WriteString(property);
        writer.WriteVariantString(value);
        return connection.CallMethodAsync(writer.CreateMessage());
    }

    private static Task SetPropertyAsync(DBusConnection connection, string path, string property, uint value)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: GeoClueService, path: path, @interface: PropertiesInterface, member: "Set", signature: "ssv");
        writer.WriteString(ClientInterface);
        writer.WriteString(property);
        writer.WriteVariantUInt32(value);
        return connection.CallMethodAsync(writer.CreateMessage());
    }

    private static Task<double> GetDoublePropertyAsync(DBusConnection connection, string path, string property)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: GeoClueService, path: path, @interface: PropertiesInterface, member: "Get", signature: "ss");
        writer.WriteString(LocationInterface);
        writer.WriteString(property);
        return connection.CallMethodAsync(writer.CreateMessage(), (m, _) => m.GetBodyReader().ReadVariantValue().GetDouble());
    }
}
