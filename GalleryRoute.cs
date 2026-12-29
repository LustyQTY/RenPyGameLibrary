using System;
using System.Collections.Generic;
using System.Linq;

namespace SaveManager
{
    // A route is only a selection shortcut. All write targets and keys still
    // come from the live discovery report and require the normal confirmation.
    internal sealed class GalleryRoute
    {
        internal string Caption;
        internal GalleryEntry[] Pending;

        internal static GalleryRoute[] Match(GameLaunch install, GalleryReport report, IEnumerable<Snapshot> records)
        {
            string id = string.IsNullOrEmpty(report.saveId) && report.local ? install.Shelf.Key : report.saveId;
            if (!report.verified || report.custom || string.IsNullOrWhiteSpace(report.version) ||
                string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(install.Root))
                return Array.Empty<GalleryRoute>();

            var enabled = new HashSet<string>(report.enabled, StringComparer.Ordinal);
            var routes = new List<GalleryRoute>();
            foreach (var record in records.Where(SnapshotStore.SingleSave))
            {
                var part = record.Parts[0];
                if (!part.Generated || part.CustomPath || part.LocalOnly != report.local ||
                    part.Version != report.version || part.SaveId != id ||
                    !Library.IgnoreCase.Equals(part.GameRoot, install.Root) ||
                    part.GalleryFields == null || part.GalleryFields.Length == 0) continue;

                var earned = new HashSet<string>(part.GalleryFields, StringComparer.Ordinal);
                // A shared condition can bind several flags into one checkbox.
                // Never select it by matching just one field or a display name.
                var matches = report.entries.Where(e => e.fields.All(earned.Contains)).ToArray();
                if (matches.Length == 0) continue;
                var pending = matches.Where(e => !e.fields.All(enabled.Contains)).ToArray();
                string status = pending.Length == 0 ? "均已解锁" : $"{pending.Length} 项待解锁";
                routes.Add(new GalleryRoute {
                    Caption = $"{status}   ·   {record.LocalTime:yyyy-MM-dd HH:mm}   ·   {record.Label}",
                    Pending = pending
                });
            }
            return routes.ToArray();
        }
    }
}
