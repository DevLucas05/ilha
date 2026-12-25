using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace Ilha;

/// <summary>Bateria dos dispositivos Bluetooth conectados que a informam, só com a ilha aberta.</summary>
sealed class BluetoothModule : IIslandModule
{
    // DEVPKEY de bateria que o Windows preenche para fones clássicos (perfil Hands-Free).
    const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    const string BluetoothGlyph = "";

    // ponytail: polling de 30 s; DeviceWatcher se conectar um fone e esperar até 30 s incomodar
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly StackPanel _rows = new() { Visibility = Visibility.Collapsed };
    string _last = "";
    bool _busy;

    public FrameworkElement CompactView { get; } = new Grid();   // nunca vai para a ilha compacta
    public FrameworkElement ExpandedView => _rows;
    public int Priority => 0;
    public event Action? Changed;

    public BluetoothModule()
    {
        _poll.Tick += async (_, _) => await UpdateAsync();
        _poll.Start();
        _ = UpdateAsync();
    }

    async Task UpdateAsync()
    {
        if (_busy) return;
        _busy = true;
        List<(string Name, int Level)> found;
        bool failed = false;
        try { found = await ReadAsync(); }
        catch (Exception) { found = []; failed = true; }   // Bluetooth desligado ou sem adaptador
        finally { _busy = false; }

        string now = string.Join(";", found) + (failed ? "!" : "");
        if (now == _last) return;
        _last = now;
        _rows.Children.Clear();
        // Falha = Bluetooth desligado ou PC sem adaptador (comum em desktop): some quieto, sem linha fixa de erro.
        foreach (var (name, level) in found)
        {
            var glyph = Ui.Glyph(BluetoothGlyph, 12, Ui.Dim);
            var label = Ui.Label(12, Ui.Dim);
            label.Text = name;
            label.Margin = new Thickness(18, 0, 40, 0);
            var percent = Ui.Label(12, Ui.Dim);
            percent.Text = level < 0 ? L.T("sem bateria") : $"{level}%";   // conectado, mas o aparelho não informa
            percent.HorizontalAlignment = HorizontalAlignment.Right;
            _rows.Children.Add(new Grid { Margin = new Thickness(0, 2, 0, 2), Children = { glyph, label, percent } });
        }
        _rows.Visibility = found.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changed?.Invoke();
    }

    static async Task<List<(string Name, int Level)>> ReadAsync()
    {
        var found = new List<(string Name, int Level)>();

        // Clássicos: a propriedade PnP guarda o último valor mesmo com o fone desligado, então só vale para
        // os pareados que estão conectados agora, casados pelo MAC (que aparece no id do nó com a bateria).
        var nodes = await DeviceInformation.FindAllAsync("", [BatteryKey], DeviceInformationKind.Device);
        foreach (var info in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
        {
            using var device = await BluetoothDevice.FromIdAsync(info.Id);
            if (device?.ConnectionStatus != BluetoothConnectionStatus.Connected) continue;
            string mac = device.BluetoothAddress.ToString("X12");
            var level = nodes
                .Where(n => n.Id.Contains(mac, StringComparison.OrdinalIgnoreCase))
                .Select(n => n.Properties.TryGetValue(BatteryKey, out var v) ? v as byte? : null)
                .FirstOrDefault(v => v != null);
            found.Add((device.Name, level ?? -1));
        }

        // BLE: serviço GATT de bateria (0x180F), característica de nível (0x2A19).
        foreach (var info in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)))
        {
            using var device = await BluetoothLEDevice.FromIdAsync(info.Id);
            if (device == null) continue;
            int level = await GattBatteryAsync(device) ?? -1;
            found.Add((device.Name, level));
        }

        // Fone com clássico e BLE aparece uma vez; prefere a entrada que tem nível de bateria.
        return found.OrderByDescending(d => d.Level).DistinctBy(d => d.Name).ToList();   // fone com clássico e BLE aparece uma vez só
    }

    static async Task<int?> GattBatteryAsync(BluetoothLEDevice device)
    {
        var services = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Uncached);
        try
        {
            foreach (var service in services.Services)
            {
                var characteristics = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Uncached);
                foreach (var c in characteristics.Characteristics)
                {
                    var read = await c.ReadValueAsync(BluetoothCacheMode.Uncached);
                    if (read.Status == GattCommunicationStatus.Success && read.Value.Length > 0)
                        return DataReader.FromBuffer(read.Value).ReadByte();
                }
            }
            return null;
        }
        finally
        {
            foreach (var service in services.Services) service.Dispose();
        }
    }
}
