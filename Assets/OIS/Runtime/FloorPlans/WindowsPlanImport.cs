#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static Ois.RoomPreview.WindowsPlanNative;

namespace Ois.RoomPreview
{
    internal static class WindowsPlanImport
    {
        const int ErrorCancelled = unchecked((int)0x800704c7);
        static readonly Guid FileOpenDialogClass = new Guid("dc1c5a9c-e88a-4dde-a5a1-60f82a20aef7");
        static readonly Guid FileOpenDialog = new Guid("d57c7288-d4ad-4768-be02-9d969532d960");
        static int picking;

        internal static Task<PlanPickResult> PickAsync(string stagingDirectory, CancellationToken cancellation)
        {
            if (cancellation.IsCancellationRequested)
                return Task.FromCanceled<PlanPickResult>(cancellation);
            if (Interlocked.CompareExchange(ref picking, 1, 0) != 0)
                return Task.FromException<PlanPickResult>(new IOException("The Windows file picker is already open."));

            var completion = new TaskCompletionSource<PlanPickResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            IntPtr owner = GetActiveWindow();
            var thread = new Thread(() =>
            {
                try
                {
                    cancellation.ThrowIfCancellationRequested();
                    var result = SelectFiles(owner);
                    cancellation.ThrowIfCancellationRequested();
                    Interlocked.Exchange(ref picking, 0);
                    completion.TrySetResult(result);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Exchange(ref picking, 0);
                    completion.TrySetCanceled(cancellation);
                }
                catch (Exception error)
                {
                    Interlocked.Exchange(ref picking, 0);
                    completion.TrySetException(error);
                }
            }) { IsBackground = true, Name = "OIS plan file picker" };
            try
            {
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            catch
            {
                Interlocked.Exchange(ref picking, 0);
                throw;
            }
            return completion.Task;
        }

        internal static Task<PlanDocumentInfo> InspectAsync(string localPath, PlanFileKind kind,
            CancellationToken cancellation) => Task.Run(() =>
        {
            using var apartment = WindowsPlanNative.Enter();
            return new PlanDocumentInfo
            {
                PageCount = kind == PlanFileKind.Pdf
                    ? WindowsPlanNative.InspectPdf(localPath, cancellation)
                    : WindowsPlanImage.Inspect(localPath, kind, cancellation)
            };
        }, cancellation);

        internal static Task RenderAsync(string localPath, PlanFileKind kind, int pageIndex, int maxSide,
            string outputPng, CancellationToken cancellation) => Task.Run(() =>
        {
            if (maxSide < 1 || maxSide > PlanImportLimits.MaxSide || pageIndex < 0)
                throw new IOException("The preview dimensions or page number are invalid.");
            using var apartment = WindowsPlanNative.Enter();
            if (kind == PlanFileKind.Pdf)
                WindowsPlanNative.RenderPdf(localPath, pageIndex, maxSide, outputPng, cancellation);
            else
            {
                if (pageIndex != 0) throw new IOException("Images have only one page.");
                WindowsPlanImage.Render(localPath, kind, maxSide, outputPng, cancellation);
            }
        }, cancellation);

        static PlanPickResult SelectFiles(IntPtr owner)
        {
            try
            {
                Check(OleInitialize(IntPtr.Zero));
                try
                {
                    using var objects = new NativeRefs();
                    IntPtr dialog = ComCreate(objects, FileOpenDialogClass, FileOpenDialog);
                    return ShowDialog(dialog, owner, objects);
                }
                finally { OleUninitialize(); }
            }
            catch (NativeFailure error)
            {
                throw new IOException("Windows could not open the floor plan file picker.", error);
            }
        }

        static PlanPickResult ShowDialog(IntPtr dialog, IntPtr owner, NativeRefs objects)
        {
            const uint noChangeDir = 0x8, fileSystem = 0x40, multiselect = 0x200,
                pathMustExist = 0x800, fileMustExist = 0x1000, dontAddToRecent = 0x02000000;
            Check(Slot<OutUInt>(dialog, 10)(dialog, out uint options)); // IFileDialog::GetOptions
            Check(Slot<SetOptions>(dialog, 9)(dialog, options | noChangeDir | fileSystem |
                multiselect | pathMustExist | fileMustExist | dontAddToRecent));
            var filter = new Filter
            {
                Name = Marshal.StringToHGlobalUni("Floor plans (*.pdf;*.png;*.jpg;*.jpeg)")
            };
            IntPtr title = IntPtr.Zero;
            try
            {
                filter.Pattern = Marshal.StringToHGlobalUni("*.pdf;*.png;*.jpg;*.jpeg");
                Check(Slot<SetFileTypes>(dialog, 4)(dialog, 1, ref filter));
                title = Marshal.StringToHGlobalUni("Choose floor plans or reference drawings");
                Check(Slot<WindowArgument>(dialog, 17)(dialog, title)); // SetTitle
                int result = Slot<WindowArgument>(dialog, 3)(dialog, owner); // IModalWindow::Show
                if (result == ErrorCancelled)
                    return new PlanPickResult { Canceled = true, Files = Array.Empty<PlanPickedFile>(), Errors = Array.Empty<string>() };
                Check(result);
            }
            finally
            {
                Marshal.FreeHGlobal(filter.Name);
                if (filter.Pattern != IntPtr.Zero) Marshal.FreeHGlobal(filter.Pattern);
                if (title != IntPtr.Zero) Marshal.FreeHGlobal(title);
            }

            Check(Slot<OutPtr>(dialog, 27)(dialog, out IntPtr rawItems)); // IFileOpenDialog::GetResults
            IntPtr items = objects.Own(rawItems);
            Check(Slot<OutUInt>(items, 7)(items, out uint count)); // IShellItemArray::GetCount
            if (count < 1 || count > PlanImportLimits.MaxFiles)
                throw new IOException("Choose between 1 and 20 files per batch.");
            var files = new PlanPickedFile[count];
            for (uint i = 0; i < count; i++)
            {
                Check(Slot<IndexOutPtr>(items, 8)(items, i, out IntPtr rawItem)); // IShellItemArray::GetItemAt
                IntPtr item = objects.Own(rawItem);
                Check(Slot<IndexOutPtr>(item, 5)(item, 0x80058000, out IntPtr fileName)); // SIGDN_FILESYSPATH
                try
                {
                    string path = Marshal.PtrToStringUni(fileName);
                    if (string.IsNullOrWhiteSpace(path)) throw new IOException("Windows did not return a selected file path.");
                    files[i] = new PlanPickedFile { Path = path, DisplayName = Path.GetFileName(path) };
                }
                finally { Marshal.FreeCoTaskMem(fileName); }
            }
            return new PlanPickResult { Files = files, Errors = Array.Empty<string>() };
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Filter { public IntPtr Name, Pattern; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetOptions(IntPtr self, uint options);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int SetFileTypes(IntPtr self, uint count, ref Filter filter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int WindowArgument(IntPtr self, IntPtr value);

        [DllImport("ole32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int OleInitialize(IntPtr reserved);

        [DllImport("ole32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern void OleUninitialize();

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr GetActiveWindow();
    }
}
#endif
