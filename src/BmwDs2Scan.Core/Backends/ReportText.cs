using System.Text;

namespace BmwDs2Scan.Backends;

/// <summary>Plain-text rendering of results, shared by the desktop app, the web page and the command line.</summary>
public static class ReportText
{
    public static string Ident(IdentResult r)
    {
        var sb = new StringBuilder();
        foreach (var f in r.Fields) sb.AppendLine($"{f.Name}: {f.Value}");
        if (r.Raw is not null) sb.AppendLine().AppendLine($"Raw answer: {r.Raw}");
        return sb.ToString();
    }

    public static string Faults(FaultReport r)
    {
        var sb = new StringBuilder();
        foreach (var f in r.Faults)
        {
            sb.AppendLine($"{f.Code}  {f.Text}");
            foreach (var d in f.Details) sb.AppendLine($"        {d.Name}: {d.Value}");
            sb.AppendLine();
        }
        if (r.Raw is not null) sb.AppendLine($"Raw fault memory: {r.Raw}");
        if (r.Note is not null) sb.AppendLine().AppendLine(r.Note);
        return sb.ToString();
    }
}
