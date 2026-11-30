using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FullscreenKit
{
    public partial class FolderPickerView
    {
        // Copy mode: mark with X, open the destination, Start copies the marked items there (background, progress bar).
        void StartCopy()
        {
            if (current == null) { ShowToast("Open the destination folder first, then press Start."); return; }
            if (markedCopy.Count == 0) { ShowToast("Mark files or folders with X first."); return; }

            var dest = current.TrimEnd('\\');
            foreach (var src in markedCopy)
            {
                var s = src.TrimEnd('\\');
                if (Directory.Exists(s) &&
                    (string.Equals(dest, s, StringComparison.OrdinalIgnoreCase) ||
                     dest.StartsWith(s + "\\", StringComparison.OrdinalIgnoreCase)))
                {
                    ShowToast("A folder can't be copied into itself.");
                    return;
                }
            }

            FileJobManager.EnqueueCopy(markedCopy.ToList(), current);
            markedCopy.Clear();
            foreach (var i in items) i.Marked = false;
            RefreshTitle();
        }

        // Delete mode: Start deletes the marked items (or the highlighted one when nothing is marked) - to the
        // Recycle Bin by default, or permanently (option). It asks first, and system folders are protected.
        void StartDelete()
        {
            var targets = markedDelete.ToList();
            var sel = List.SelectedItem as PickItem;
            if (targets.Count == 0 && sel != null && (sel.Kind == PickKind.Folder || sel.Kind == PickKind.File)) targets.Add(sel.Path);
            if (targets.Count == 0) { ShowToast("Highlight or mark a file or folder first."); return; }

            var protectedItem = targets.FirstOrDefault(FileOps.IsProtected);
            if (protectedItem != null)
            {
                ShowToast("Protected, it can't be deleted: " + Path.GetFileName(protectedItem.TrimEnd('\\')));
                return;
            }

            bool permanent = Settings.DeletePermanent;
            bool anyInBin = targets.Any(RecycleBin.IsInBin);
            if (Settings.ConfirmDelete && opt.Confirm != null)
            {
                var what = targets.Count == 1
                    ? "\"" + (sel != null && sel.Path == targets[0] ? sel.Text : Path.GetFileName(targets[0].TrimEnd('\\'))) + "\""
                    : targets.Count + " items";
                var how = permanent || anyInBin ? "PERMANENTLY (this cannot be undone)" : "to the Recycle Bin";
                if (!opt.Confirm("Delete " + what + " " + how + "?", "Delete")) return;
            }

            FileJobManager.EnqueueDelete(targets, permanent);
            markedDelete.Clear();
            foreach (var i in items) i.Marked = false;
            RefreshTitle();
        }
    }
}
