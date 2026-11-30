using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FullscreenKit
{
    public sealed class JobProgress
    {
        public bool Running;
        public int Percent;
        public string Name = "";
        public string Verb = "";   // Moving / Copying / Deleting
        public int Index;          // 1-based item being processed
        public int Count;          // items in the current job
        public int Queued;         // jobs waiting after this one
    }

    public enum FileJobKind { Move, Copy, Delete }

    /// <summary>
    /// Moves, copies and deletes files/folders on a background thread, one job at a time. Keeps running when the picker is
    /// closed; a reopened picker reads Snapshot() and subscribes to Changed.
    /// Move: same drive = instant rename, other drive = copy with progress and the original is removed only after
    /// everything was copied. Delete: to the Recycle Bin (Windows warns if an item can't go there) or permanently.
    /// </summary>
    public static class FileJobManager
    {
        sealed class Job { public List<string> Sources; public string Dest; public FileJobKind Kind; public bool Permanent; }
        sealed class Item { public string Source, Target; public bool IsDir, NeedsCopy; public long Weight; }

        static readonly object gate = new object();
        static readonly Queue<Job> queue = new Queue<Job>();
        static readonly Stopwatch throttle = Stopwatch.StartNew();
        static IPlayniteAPI api;
        static bool running;
        static JobProgress state = new JobProgress();

        /// <summary>Raised from the worker thread; marshal to the UI thread in the handler.</summary>
        public static event Action Changed;

        public static void Init(IPlayniteAPI playniteApi) { api = playniteApi; }

        public static JobProgress Snapshot()
        {
            lock (gate)
            {
                return new JobProgress
                {
                    Running = state.Running, Percent = state.Percent, Name = state.Name, Verb = state.Verb,
                    Index = state.Index, Count = state.Count, Queued = queue.Count
                };
            }
        }

        public static void Enqueue(IList<string> sources, string destFolder)
        {
            Add(new Job { Sources = sources.ToList(), Dest = destFolder, Kind = FileJobKind.Move });
        }

        public static void EnqueueCopy(IList<string> sources, string destFolder)
        {
            Add(new Job { Sources = sources.ToList(), Dest = destFolder, Kind = FileJobKind.Copy });
        }

        public static void EnqueueDelete(IList<string> sources, bool permanent)
        {
            Add(new Job { Sources = sources.ToList(), Kind = FileJobKind.Delete, Permanent = permanent });
        }

        static string VerbOf(FileJobKind kind)
        {
            return kind == FileJobKind.Copy ? "Copying" : kind == FileJobKind.Delete ? "Deleting" : "Moving";
        }

        static void Add(Job job)
        {
            bool start;
            lock (gate)
            {
                queue.Enqueue(job);
                start = !running;
                running = true;
                if (start) state = new JobProgress { Running = true, Count = job.Sources.Count, Verb = VerbOf(job.Kind) };
            }
            Raise();
            if (start) Task.Factory.StartNew(Worker, TaskCreationOptions.LongRunning);
        }

        static void Raise() { try { Changed?.Invoke(); } catch { } }

        static void Worker()
        {
            while (true)
            {
                Job job;
                lock (gate)
                {
                    if (queue.Count == 0) { running = false; state = new JobProgress(); break; }
                    job = queue.Dequeue();
                    state = new JobProgress { Running = true, Count = job.Sources.Count, Verb = VerbOf(job.Kind) };
                }
                Raise();
                try
                {
                    if (job.Kind == FileJobKind.Delete) RunDelete(job); else RunTransfer(job);
                }
                catch (Exception ex) { Notify("Quick Add: " + VerbOf(job.Kind).ToLowerInvariant() + " failed - " + ex.Message, NotificationType.Error); }
            }
            Raise();
        }

        static void Update(int index, int count, string name, long done, long total, bool force)
        {
            if (!force && throttle.ElapsedMilliseconds < 100) return;
            throttle.Restart();
            lock (gate)
            {
                state.Running = true;
                state.Index = index;
                state.Count = count;
                state.Name = name;
                state.Percent = total > 0 ? (int)Math.Min(100, done * 100 / total) : 0;
            }
            Raise();
        }

        // ============================ move / copy ============================

        static void RunTransfer(Job job)
        {
            bool copyMode = job.Kind == FileJobKind.Copy;
            var settings = QuickSettings.Current;
            var destTrim = job.Dest.TrimEnd('\\');
            var items = new List<Item>();
            int skipped = 0;

            foreach (var src in job.Sources.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var srcTrim = src.TrimEnd('\\');
                bool isDir = Directory.Exists(srcTrim);
                if (!isDir && !File.Exists(srcTrim)) { skipped++; continue; }

                var parent = Path.GetDirectoryName(srcTrim);
                if (!copyMode && string.Equals((parent ?? "").TrimEnd('\\'), destTrim, StringComparison.OrdinalIgnoreCase)) { skipped++; continue; } // already there
                if (isDir && IsSameOrInside(destTrim, srcTrim)) { skipped++; continue; }                                                           // into itself

                // taking something out of the Recycle Bin gives it back its original name
                var name = RecycleBin.DisplayName(srcTrim, Path.GetFileName(srcTrim));
                var target = Path.Combine(job.Dest, name);
                if (File.Exists(target) || Directory.Exists(target))
                {
                    int policy = copyMode ? settings.CopyConflict : settings.MoveConflict; // 0 = skip, 1 = keep both
                    if (policy != 1) { skipped++; continue; }
                    target = UniqueTarget(job.Dest, name, isDir);
                }

                bool needsCopy = copyMode || !SameVolume(srcTrim, job.Dest);
                items.Add(new Item
                {
                    Source = srcTrim, Target = target, IsDir = isDir, NeedsCopy = needsCopy,
                    Weight = needsCopy ? Math.Max(1, SizeOf(srcTrim, isDir)) : 1
                });
            }

            long total = items.Sum(i => i.Weight), done = 0;
            int ok = 0, failed = 0;
            var pairs = new List<KeyValuePair<string, string>>();
            string firstError = null;
            Item last = null;

            for (int idx = 0; idx < items.Count; idx++)
            {
                var it = items[idx];
                int index = idx + 1, count = items.Count;
                var shown = Path.GetFileName(it.Target);
                long baseDone = done;
                Update(index, count, shown, done, total, true);
                try
                {
                    if (!it.NeedsCopy)
                    {
                        if (it.IsDir) Directory.Move(it.Source, it.Target); else File.Move(it.Source, it.Target);
                    }
                    else
                    {
                        CopyAcross(it, bytes => Update(index, count, shown, baseDone + bytes, total, false), copyMode);
                    }
                    if (!copyMode && RecycleBin.IsInBin(it.Source)) RecycleBin.DeleteCompanion(it.Source);
                    done += it.Weight;
                    ok++;
                    last = it;
                    if (!copyMode) pairs.Add(new KeyValuePair<string, string>(it.Source, it.Target));
                }
                catch (Exception ex)
                {
                    failed++;
                    if (firstError == null) firstError = ex.Message;
                    done += it.Weight;
                }
            }
            Update(items.Count, items.Count, "", total, total, true);

            int libUpdated = 0;
            if (pairs.Count > 0 && settings.UpdateLibraryPaths)
            {
                try { libUpdated = LibraryPathUpdater.UpdateOnUi(api, pairs); } catch { }
            }

            // ----- notification -----
            var verb = copyMode ? "copied" : "moved";
            var destName = string.IsNullOrEmpty(Path.GetFileName(destTrim)) ? job.Dest : Path.GetFileName(destTrim);
            var extra = skipped > 0 ? " (" + skipped + " skipped: " + (copyMode ? "" : "already there, ") + "missing or name conflict)" : "";
            if (libUpdated > 0) extra += " - " + libUpdated + " library game(s) updated";

            if (failed > 0)
                Notify("Quick Add: " + ok + " " + verb + ", " + failed + " failed - " + firstError + extra, NotificationType.Error);
            else if (ok == 1 && last != null)
                Notify((last.IsDir ? "Folder " : "File ") + verb + ": " + Path.GetFileName(last.Target) + " → " + destName + extra, NotificationType.Info);
            else if (ok > 1)
                Notify(ok + " items " + verb + " to \"" + destName + "\"" + extra, NotificationType.Info);
            else
                Notify("Quick Add: nothing was " + verb + extra, NotificationType.Info);
        }

        // ----- copy (and move across drives) -----

        static void CopyAcross(Item it, Action<long> progress, bool keepOriginal)
        {
            long copied = 0;
            if (!it.IsDir)
            {
                try { CopyFile(it.Source, it.Target, n => { copied += n; progress(copied); }); }
                catch { try { if (File.Exists(it.Target)) File.Delete(it.Target); } catch { } throw; }
                if (!keepOriginal) RemoveOriginal(() => { File.SetAttributes(it.Source, FileAttributes.Normal); File.Delete(it.Source); });
                return;
            }

            bool created = false;
            try
            {
                Directory.CreateDirectory(it.Target);
                created = true;
                var srcLen = it.Source.Length + 1;
                foreach (var d in Directory.EnumerateDirectories(it.Source, "*", SearchOption.AllDirectories))
                    Directory.CreateDirectory(Path.Combine(it.Target, d.Substring(srcLen)));
                foreach (var f in Directory.EnumerateFiles(it.Source, "*", SearchOption.AllDirectories))
                    CopyFile(f, Path.Combine(it.Target, f.Substring(srcLen)), n => { copied += n; progress(copied); });
            }
            catch
            {
                if (created) { try { Directory.Delete(it.Target, true); } catch { } } // never leave a half copy behind
                throw;
            }
            if (!keepOriginal) RemoveOriginal(() => DeleteDir(it.Source));
        }

        static void RemoveOriginal(Action delete)
        {
            try { delete(); }
            catch (Exception ex) { throw new IOException("copied, but could not remove the original (" + ex.Message + ")"); }
        }

        static void CopyFile(string src, string dst, Action<int> onBytes)
        {
            var buffer = new byte[1 << 20];
            using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length))
            using (var output = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length))
            {
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, n);
                    onBytes(n);
                }
            }
            try
            {
                File.SetCreationTime(dst, File.GetCreationTime(src));
                File.SetLastWriteTime(dst, File.GetLastWriteTime(src));
                File.SetAttributes(dst, File.GetAttributes(src));
            }
            catch { }
        }

        // ============================ delete ============================

        static void RunDelete(Job job)
        {
            var items = job.Sources.Select(s => s.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(s => Directory.Exists(s) || File.Exists(s)).ToList();

            int recycled = 0, permanent = 0, kept = 0, failed = 0;
            string firstError = null;

            for (int i = 0; i < items.Count; i++)
            {
                var src = items[i];
                var name = RecycleBin.DisplayName(src, Path.GetFileName(src));
                Update(i + 1, items.Count, name, i, items.Count, true);

                bool inBin = RecycleBin.IsInBin(src); // something already in the bin can only be deleted for good
                try
                {
                    if (job.Permanent || inBin)
                    {
                        DeletePermanently(src);
                        if (inBin) RecycleBin.DeleteCompanion(src);
                        permanent++;
                    }
                    else
                    {
                        bool aborted;
                        int rc = RecycleNative.Recycle(src, out aborted);
                        if (rc != 0) throw new IOException("Windows could not send it to the Recycle Bin (error 0x" + rc.ToString("X") + ")");
                        if (aborted) kept++; else recycled++; // aborted = Windows warned that it can't be recycled and the answer was No
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    if (firstError == null) firstError = ex.Message;
                }
            }
            Update(items.Count, items.Count, "", items.Count, items.Count, true);

            var parts = new List<string>();
            if (recycled > 0) parts.Add(recycled + " sent to the Recycle Bin");
            if (permanent > 0) parts.Add(permanent + " deleted permanently");
            if (kept > 0) parts.Add(kept + " kept (not deleted)");
            if (failed > 0) parts.Add(failed + " failed - " + firstError);

            if (parts.Count == 0) Notify("Quick Add: nothing was deleted.", NotificationType.Info);
            else Notify("Quick Add: " + string.Join(", ", parts) + ".", failed > 0 ? NotificationType.Error : NotificationType.Info);
        }

        static void DeletePermanently(string path)
        {
            if (Directory.Exists(path)) DeleteDir(path);
            else { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); }
        }

        static void DeleteDir(string dir)
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
            }
            Directory.Delete(dir, true);
        }

        // ============================ helpers ============================

        static string UniqueTarget(string dest, string name, bool isDir)
        {
            var baseName = isDir ? name : Path.GetFileNameWithoutExtension(name);
            var ext = isDir ? "" : Path.GetExtension(name);
            for (int i = 2; i < 1000; i++)
            {
                var candidate = Path.Combine(dest, baseName + " (" + i + ")" + ext);
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
            return Path.Combine(dest, baseName + " (" + Guid.NewGuid().ToString("N").Substring(0, 6) + ")" + ext);
        }

        static bool SameVolume(string a, string b)
        {
            return string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);
        }

        static bool IsSameOrInside(string path, string folder)
        {
            path = path.TrimEnd('\\'); folder = folder.TrimEnd('\\');
            return string.Equals(path, folder, StringComparison.OrdinalIgnoreCase) ||
                   path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static long SizeOf(string path, bool isDir)
        {
            try
            {
                if (!isDir) return new FileInfo(path).Length;
                return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            }
            catch { return 1; }
        }

        static void Notify(string text, NotificationType type)
        {
            var a = api;
            if (a == null) return;
            Action add = () => a.Notifications.Add(new NotificationMessage("QuickAddJob_" + Guid.NewGuid().ToString("N"), text, type));
            try
            {
                var dispatcher = a.MainView.UIDispatcher;
                if (dispatcher != null) dispatcher.BeginInvoke(add); else add();
            }
            catch { try { add(); } catch { } }
        }
    }
}
