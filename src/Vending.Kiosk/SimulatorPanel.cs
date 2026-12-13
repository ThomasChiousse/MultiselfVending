using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Payment;
using Vending.Hardware.Simulators;
using Vending.Kiosk.Core.Composition;
using Vending.Kiosk.Core.Infrastructure;

namespace Vending.Kiosk;

/// <summary>Developer window shown in simulator mode: plays the customer's hands and the machine's moods.</summary>
public sealed class SimulatorPanel : Window
{
    private readonly TextBlock _log = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };

    public SimulatorPanel(SimulatorDevices sims, KioskContext context)
    {
        ArgumentNullException.ThrowIfNull(sims);
        ArgumentNullException.ThrowIfNull(context);
        Title = "Simulateur";
        Width = 380;
        Height = 900;
        Left = 20;
        Top = 20;
        var root = new StackPanel { Margin = new Thickness(12) };
        Content = new ScrollViewer { Content = root };

        if (sims.Scanner is { } scanner)
        {
            root.Children.Add(Header("Lecteur QR code (compte client)"));
            var code = new TextBox { Margin = new Thickness(4), Text = "DEMO1" };
            var row = new DockPanel();
            var scan = Btn("Scanner", () => { scanner.Scan(code.Text); Log($"QR code {code.Text} présenté"); });
            DockPanel.SetDock(scan, Dock.Right);
            row.Children.Add(scan);
            row.Children.Add(code);
            root.Children.Add(row);
        }

        if (sims.AgeCamera is { } camera)
        {
            root.Children.Add(Header("Caméra ICU — âge vu par la caméra"));
            var status = new TextBlock { Margin = new Thickness(4), Text = "Personne devant la caméra" };
            var ages = new WrapPanel();
            void Set(int? age)
            {
                camera.NextAge = age;
                status.Text = age is { } a ? $"Visage de {a} ans" : "Personne devant la caméra";
                Log(status.Text);
            }
            ages.Children.Add(Btn("Personne", () => Set(null)));
            foreach (var age in new[] { 15, 17, 19, 22, 35 }) ages.Children.Add(Btn($"{age} ans", () => Set(age)));
            root.Children.Add(ages);
            root.Children.Add(status);
        }

        if (sims.CoinChanger is { } coins)
        {
            root.Children.Add(Header("Monnayeur"));
            var row = new WrapPanel();
            foreach (var c in SimulatedCoinChanger.Coins)
                row.Children.Add(Btn(c.ToString("0.00 €", CultureInfo.GetCultureInfo("fr-FR")), () =>
                {
                    if (!coins.Insert(c)) Log($"Pièce {c:0.00} refusée (monnayeur inactif)");
                }));
            root.Children.Add(row);
            root.Children.Add(Btn("Tubes vides (pas de rendu)", () => coins.SetTubes(0)));
            root.Children.Add(Btn("Tubes pleins", () => coins.SetTubes(20)));
        }

        if (sims.Terminal is { } terminal)
        {
            root.Children.Add(Header("Terminal CB — prochaine carte"));
            var row = new WrapPanel();
            foreach (var outcome in Enum.GetValues<PaymentOutcome>())
                row.Children.Add(Btn(outcome.ToString(), () => { terminal.NextAuthorization = outcome; Log($"Prochaine carte : {outcome}"); }));
            root.Children.Add(row);
            terminal.Operation += (_, text) => Dispatcher.BeginInvoke(() => Log(text));
        }

        if (sims.Machines is { } machines)
        {
            root.Children.Add(Header("Portes (ouvrir = écran gestionnaire)"));
            foreach (var m in machines.Machines)
            {
                var row = new WrapPanel();
                row.Children.Add(Btn($"Ouvrir porte {context.MachineLabel(m.Machine)}", () => { machines.SetDoor(m.Machine, true); Log($"Porte {m.Machine} ouverte"); }));
                row.Children.Add(Btn("Fermer", () => { machines.SetDoor(m.Machine, false); Log($"Porte {m.Machine} fermée"); }));
                root.Children.Add(row);
            }
        }

        if (sims.Channels is { } layout)
        {
            root.Children.Add(Header("Voies branchées (Détecter les voies)"));
            var machine = new ComboBox { Margin = new Thickness(4), ItemsSource = new[] { 0, 1, 2, 3 }, SelectedIndex = 0 };
            var tray = new ComboBox { Margin = new Thickness(4), ItemsSource = Enumerable.Range(1, 8).ToList(), SelectedIndex = 0 };
            var channel = new ComboBox { Margin = new Thickness(4), ItemsSource = Enumerable.Range(1, 10).ToList(), SelectedIndex = 0 };
            var row = new WrapPanel();
            row.Children.Add(new TextBlock { Text = "Machine / plateau / voie", VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(machine);
            row.Children.Add(tray);
            row.Children.Add(channel);
            root.Children.Add(row);
            ChannelAddress Selected() => new((int)machine.SelectedItem, (int)tray.SelectedItem + 10, (int)channel.SelectedItem - 1);
            var buttons = new WrapPanel();
            buttons.Children.Add(Btn("Brancher", () => { layout.Plug(Selected()); Log($"Voie {Selected()} branchée"); }));
            buttons.Children.Add(Btn("Débrancher", () => { layout.Unplug(Selected()); Log($"Voie {Selected()} débranchée"); }));
            root.Children.Add(buttons);
        }

        if (sims.Dispenser is { } dispenser)
        {
            root.Children.Add(Header("Distributeur"));
            var hatch = Btn("Récupérer les produits (trappe : 0)", dispenser.CollectAll);
            dispenser.HatchChanged += (_, n) => Dispatcher.BeginInvoke(() => hatch.Content = $"Récupérer les produits (trappe : {n})");
            root.Children.Add(hatch);

            var channels = new ComboBox { Margin = new Thickness(4), ItemsSource = context.Inventory.Channels.Select(c => c.Address).OrderBy(a => a.Tray).ThenBy(a => a.Channel).ToList() };
            channels.SelectedIndex = 0;
            root.Children.Add(channels);
            var row = new WrapPanel();
            foreach (var fault in Enum.GetValues<SimulatedFault>())
                row.Children.Add(Btn(fault.ToString(), () =>
                {
                    if (channels.SelectedItem is ChannelAddress a) { dispenser.SetFault(a, fault); Log($"Voie {a} : {fault}"); }
                }));
            root.Children.Add(row);
        }

        root.Children.Add(Header("Journal"));
        root.Children.Add(_log);
    }

    private void Log(string text) => _log.Text = $"{DateTime.Now:HH:mm:ss} {text}\n" + _log.Text;

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = FontWeights.Bold, FontSize = 16, Margin = new Thickness(0, 14, 0, 4), Foreground = Brushes.SteelBlue };

    private static Button Btn(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(4), Padding = new Thickness(8, 4, 8, 4) };
        b.Click += (_, _) => click();
        return b;
    }
}
