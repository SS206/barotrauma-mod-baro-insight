using System;
using System.Linq;
using System.Text;
using Barotrauma;
using Barotrauma.Plugins;
using BaroInsight.Data;

namespace BaroInsight;

internal static class Commands
{
    private static IDebugConsole? console;

    public static void Register(IDebugConsole? debugConsole)
    {
        console = debugConsole;
        console?.RegisterCommand("iteminfo.dump", "Prints the BaroInsight descriptor for the selected item.", CommandFlags.DoNotRelayToServer, OnDump);
        console?.RegisterCommand("iteminfo.dumpall", "Writes BaroInsight descriptors for all loaded items to BaroInsight-dump.txt.", CommandFlags.DoNotRelayToServer, OnDumpAll);
    }

    public static void Deregister(IDebugConsole? debugConsole)
    {
        debugConsole?.DeregisterCommand("iteminfo.dump");
        debugConsole?.DeregisterCommand("iteminfo.dumpall");
        console = null;
    }

    public static void ReportError(Exception e)
        => console?.NewMessage($"[BaroInsight] {e.GetType().Name}: {e.Message}", Microsoft.Xna.Framework.Color.Red);

    private static void OnDump(string[] args)
    {
        if (console == null) { return; }

        Item? item = Character.Controlled?.SelectedItem;
        if (item?.Prefab == null)
        {
            console.NewMessage("[BaroInsight] No item selected.", Microsoft.Xna.Framework.Color.Yellow);
            return;
        }

        console.NewMessage(Format(item), Microsoft.Xna.Framework.Color.LightGray);
    }

    private static void OnDumpAll(string[] args)
    {
        if (console == null) { return; }

        var builder = new StringBuilder();
        int count = 0;
        foreach (Item item in Item.ItemList.ToList())
        {
            try
            {
                builder.AppendLine(Format(item));
                count++;
            }
            catch (Exception e)
            {
                builder.AppendLine($"[{item?.Prefab?.Identifier.Value}] ERROR {e.GetType().Name}: {e.Message}");
            }
        }

        try
        {
            System.IO.File.WriteAllText("BaroInsight-dump.txt", builder.ToString());
            console.NewMessage($"[BaroInsight] Dumped {count} items to BaroInsight-dump.txt", Microsoft.Xna.Framework.Color.Lime);
        }
        catch (Exception e)
        {
            console.NewMessage($"[BaroInsight] Failed to write dump: {e.Message}", Microsoft.Xna.Framework.Color.Red);
        }
    }

    private static string Format(Item item)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"[BaroInsight] {item.Prefab.Identifier}");

        Append(builder, DescriptorBuilder.Build(item, modding: false), "short");
        Append(builder, DescriptorBuilder.Build(item, modding: true), "modding");
        return builder.ToString().TrimEnd();
    }

    private static void Append(StringBuilder builder, ItemDescriptor? descriptor, string label)
    {
        if (descriptor == null) { return; }

        builder.AppendLine($"  --- {label} ---");
        foreach (InfoSection section in descriptor.OrderedSections(showShift: true, showModding: true))
        {
            builder.AppendLine($"  [{section.Title}] ({section.Gate})");
            foreach (InfoLine line in section.Lines)
            {
                builder.AppendLine($"    {line.Label} = {line.Value}");
            }
        }
    }
}
