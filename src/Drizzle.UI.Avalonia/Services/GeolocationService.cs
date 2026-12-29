using Drizzle.Common.Exceptions;
using Drizzle.Common.Services;
using System;
using System.Threading.Tasks;
using Tmds.DBus;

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
    private const string GeoClueService = "org.freedesktop.GeoClue2";
    private static readonly TimeSpan LocationTimeout = TimeSpan.FromSeconds(30);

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
    // Errors reuse the location strings shared with Windows (already translated.)
    private async Task<GeoLocation> GetGeoClueLocationAsync()
    {
        try
        {
            using var connection = new Connection(Address.System);
            await connection.ConnectAsync();

            var manager = connection.CreateProxy<IGeoClueManager>(GeoClueService, "/org/freedesktop/GeoClue2/Manager");
            var client = connection.CreateProxy<IGeoClueClient>(GeoClueService, await manager.GetClientAsync());
            await client.SetAsync("DesktopId", DesktopId);
            await client.SetAsync("RequestedAccuracyLevel", CityAccuracyLevel);

            var locationUpdated = new TaskCompletionSource<ObjectPath>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var watcher = await client.WatchLocationUpdatedAsync(
                (e) => locationUpdated.TrySetResult(e.newLocation),
                (ex) => locationUpdated.TrySetException(ex));

            await client.StartAsync();
            try
            {
                var locationPath = await locationUpdated.Task.WaitAsync(LocationTimeout);
                var location = connection.CreateProxy<IGeoClueLocation>(GeoClueService, locationPath);
                return new GeoLocation()
                {
                    Latitude = (float)await location.GetAsync<double>("Latitude"),
                    Longitude = (float)await location.GetAsync<double>("Longitude")
                };
            }
            finally
            {
                try { await client.StopAsync(); } catch { /* Client is removed when the connection closes anyway. */ }
            }
        }
        catch (DBusException ex) when (ex.ErrorName == "org.freedesktop.DBus.Error.AccessDenied")
        {
            throw new AccessDeniedException(resources.GetString("StringGeolocationErrorAccessDenied"), ex);
        }
        catch (DBusException ex) when (ex.ErrorName == "org.freedesktop.DBus.Error.ServiceUnknown")
        {
            throw new UnspecifiedException(resources.GetString("StringGeolocationErrorAccessUnspecified"), ex);
        }
        catch (TimeoutException ex)
        {
            throw new UnspecifiedException(resources.GetString("StringGeolocationErrorAccessUnspecified"), ex);
        }
    }
}

[DBusInterface("org.freedesktop.GeoClue2.Manager")]
public interface IGeoClueManager : IDBusObject
{
    Task<ObjectPath> GetClientAsync();
}

[DBusInterface("org.freedesktop.GeoClue2.Client")]
public interface IGeoClueClient : IDBusObject
{
    Task StartAsync();
    Task StopAsync();
    Task<IDisposable> WatchLocationUpdatedAsync(Action<(ObjectPath oldLocation, ObjectPath newLocation)> handler, Action<Exception>? onError = null);
    Task<T> GetAsync<T>(string prop);
    Task SetAsync(string prop, object val);
}

[DBusInterface("org.freedesktop.GeoClue2.Location")]
public interface IGeoClueLocation : IDBusObject
{
    Task<T> GetAsync<T>(string prop);
}
