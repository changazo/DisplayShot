using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    /// <summary>
    /// Native WinRT/Direct3D11 Windows.Graphics.Capture (WGC) single-frame isolated window grabber (CAP-07, P-05, R-12).
    /// Implemented via explicit COM vtable delegates in pure C# 5 / .NET Framework 4.x with zero SDK or WinMD dependencies.
    /// Lazy-loaded only when invoked on Windows 10 1903+ (build 18362+); fails closed on Linux, older OS builds,
    /// minimized/cloaked windows, and protected display affinity (WDA_EXCLUDEFROMCAPTURE / WDA_MONITOR).
    /// Note: Live GPU/WinRT execution requires real Windows 10/11 hardware verification (PENDING_WINDOWS).
    /// </summary>
    public static class WindowsGraphicsCaptureInterop
    {
        private const int S_OK = 0;
        private const int S_FALSE = 1;
        private const int RO_INIT_MULTITHREADED = 1;
        private const int RPC_E_CHANGED_MODE = unchecked((int)0x80010106);

        private const uint D3D_DRIVER_TYPE_HARDWARE = 1;
        private const uint D3D_DRIVER_TYPE_WARP = 5;
        private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
        private const uint D3D11_SDK_VERSION = 7;
        private const uint D3D11_USAGE_STAGING = 3;
        private const uint D3D11_CPU_ACCESS_READ = 0x20000;
        private const uint D3D11_MAP_READ = 1;
        private const int DirectXPixelFormat_B8G8R8A8UIntNormalized = 87;

        private const uint WDA_NONE = 0x00000000;
        private const int DWMWA_CLOAKED = 14;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

        private static readonly Guid IID_IDXGIDevice = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
        private static readonly Guid IID_ID3D11Texture2D = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
        private static readonly Guid IID_IGraphicsCaptureItemInterop = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
        private static readonly Guid IID_IGraphicsCaptureItem = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        private static readonly Guid IID_IDirect3D11CaptureFramePoolStatics2 = new Guid("589B103F-6BBC-5DF5-A991-02E28B3B66D5");
        private static readonly Guid IID_IDirect3DDxgiInterfaceAccess = new Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");

        [StructLayout(LayoutKind.Sequential)]
        private struct SizeInt32
        {
            public int Width;
            public int Height;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DXGI_SAMPLE_DESC
        {
            public uint Count;
            public uint Quality;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_TEXTURE2D_DESC
        {
            public uint Width;
            public uint Height;
            public uint MipLevels;
            public uint ArraySize;
            public uint Format;
            public DXGI_SAMPLE_DESC SampleDesc;
            public uint Usage;
            public uint BindFlags;
            public uint CPUAccessFlags;
            public uint MiscFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3D11_MAPPED_SUBRESOURCE
        {
            public IntPtr pData;
            public uint RowPitch;
            public uint DepthPitch;
        }

        // COM vtable delegates (zero WinMD / SDK dependencies)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateForWindowFn(IntPtr interop, IntPtr hwnd, ref Guid iid, out IntPtr item);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetItemSizeFn(IntPtr item, out SizeInt32 size);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateFreeThreadedPoolFn(IntPtr statics, IntPtr d3dDevice, int pixelFormat, int numberOfBuffers, SizeInt32 size, out IntPtr pool);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int TryGetNextFrameFn(IntPtr pool, out IntPtr frame);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateCaptureSessionFn(IntPtr pool, IntPtr item, out IntPtr session);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int StartCaptureFn(IntPtr session);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetFrameSurfaceFn(IntPtr frame, out IntPtr surface);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetDxgiInterfaceFn(IntPtr access, ref Guid iid, out IntPtr dxgiObj);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void GetTextureDescFn(IntPtr tex, out D3D11_TEXTURE2D_DESC desc);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTexture2DFn(IntPtr device, ref D3D11_TEXTURE2D_DESC desc, IntPtr initialData, out IntPtr texture);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void CopyResourceFn(IntPtr ctx, IntPtr dst, IntPtr src);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MapResourceFn(IntPtr ctx, IntPtr resource, uint subresource, uint mapType, uint mapFlags, out D3D11_MAPPED_SUBRESOURCE mapped);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void UnmapResourceFn(IntPtr ctx, IntPtr resource, uint subresource);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CloseClosableFn(IntPtr closable);

        /// <summary>
        /// Inspects live Win32 window visibility/protection flags without scraping content.
        /// Fails closed on protected display affinity (WDA_EXCLUDEFROMCAPTURE / WDA_MONITOR), minimized, or cloaked windows.
        /// </summary>
        public static bool InspectWindowEligibility(
            IntPtr hwnd,
            out IntRect bounds,
            out string code,
            out string subcode,
            out string error)
        {
            bounds = IntRect.Empty;
            if (!WindowBoundaryCycler.IsWindowsPlatform())
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = "UNAVAILABLE_ON_THIS_HOST";
                error = "Windows.Graphics.Capture is unavailable on non-Windows host.";
                return false;
            }
            if (hwnd == IntPtr.Zero)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                subcode = null;
                error = "Window handle cannot be zero.";
                return false;
            }

            try
            {
                bool visible = IsWindowVisible(hwnd);
                bool minimized = IsIconic(hwnd);
                int cloakedVal = 0;
                bool cloaked = DwmGetWindowAttributeInt(hwnd, DWMWA_CLOAKED, out cloakedVal, sizeof(int)) == 0 && cloakedVal != 0;
                uint affinity = WDA_NONE;
                bool protectedAffinity = GetWindowDisplayAffinity(hwnd, out affinity) && affinity != WDA_NONE;

                RECT r;
                if (DwmGetWindowAttributeRect(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT))) == 0)
                    bounds = IntRect.FromLtrb(r.Left, r.Top, r.Right, r.Bottom);
                else if (GetWindowRect(hwnd, out r))
                    bounds = IntRect.FromLtrb(r.Left, r.Top, r.Right, r.Bottom);

                return IsolatedWindowCapture.ValidateTargetWindow(
                    visible, minimized, cloaked, protectedAffinity, bounds, out code, out subcode, out error);
            }
            catch (Exception ex)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = "UNAVAILABLE_ON_THIS_HOST";
                error = "Win32 window inspection failed: " + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Captures a single truly isolated frame of the target HWND via Windows.Graphics.Capture + Direct3D11.
        /// Sets TrulyIsolated = true ONLY when WGC frame readback actually succeeds.
        /// </summary>
        public static IsolatedCaptureResult TryCaptureWindowSingleFrame(IntPtr hwnd, int timeoutMs)
        {
            IntRect bounds;
            string vCode, vSub, vErr;
            if (!InspectWindowEligibility(hwnd, out bounds, out vCode, out vSub, out vErr))
                return IsolatedCaptureResult.Failure(vCode, vSub, vErr);

            WindowIsolationCapability cap = IsolatedWindowCapture.ProbeCapability();
            if (!cap.WgcAvailable)
                return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, "UNAVAILABLE_ON_THIS_HOST", cap.WgcReason);

            int maxWait = timeoutMs > 0 ? Math.Min(5000, timeoutMs) : 1500;
            bool shouldUninit = false;

            IntPtr d3dDevice = IntPtr.Zero;
            IntPtr d3dContext = IntPtr.Zero;
            IntPtr dxgiDevice = IntPtr.Zero;
            IntPtr winrtDevice = IntPtr.Zero;
            IntPtr hItemClass = IntPtr.Zero;
            IntPtr itemInterop = IntPtr.Zero;
            IntPtr captureItem = IntPtr.Zero;
            IntPtr hPoolClass = IntPtr.Zero;
            IntPtr poolStatics = IntPtr.Zero;
            IntPtr framePool = IntPtr.Zero;
            IntPtr session = IntPtr.Zero;
            IntPtr frame = IntPtr.Zero;
            IntPtr surface = IntPtr.Zero;
            IntPtr dxgiAccess = IntPtr.Zero;
            IntPtr gpuTex = IntPtr.Zero;
            IntPtr stagingTex = IntPtr.Zero;

            try
            {
                int roHr = RoInitialize(RO_INIT_MULTITHREADED);
                if (roHr == S_OK || roHr == S_FALSE) shouldUninit = true;
                else if (roHr != RPC_E_CHANGED_MODE)
                    return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, "UNAVAILABLE_ON_THIS_HOST", FormatHr("RoInitialize failed", roHr));

                // 1. Create Direct3D11 device (Hardware -> WARP fallback)
                uint featLevel;
                int hr = D3D11CreateDevice(IntPtr.Zero, D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    IntPtr.Zero, 0, D3D11_SDK_VERSION, out d3dDevice, out featLevel, out d3dContext);
                if (hr != S_OK || d3dDevice == IntPtr.Zero)
                {
                    hr = D3D11CreateDevice(IntPtr.Zero, D3D_DRIVER_TYPE_WARP, IntPtr.Zero, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                        IntPtr.Zero, 0, D3D11_SDK_VERSION, out d3dDevice, out featLevel, out d3dContext);
                }
                if (hr != S_OK || d3dDevice == IntPtr.Zero || d3dContext == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, "UNAVAILABLE_ON_THIS_HOST", FormatHr("D3D11CreateDevice failed", hr));

                Guid iidDxgi = IID_IDXGIDevice;
                hr = Marshal.QueryInterface(d3dDevice, ref iidDxgi, out dxgiDevice);
                if (hr != S_OK || dxgiDevice == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("QueryInterface(IDXGIDevice) failed", hr));

                hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out winrtDevice);
                if (hr != S_OK || winrtDevice == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, "UNAVAILABLE_ON_THIS_HOST", FormatHr("CreateDirect3D11DeviceFromDXGIDevice failed", hr));

                // 2. Create GraphicsCaptureItem for HWND via IGraphicsCaptureItemInterop
                string itemClass = "Windows.Graphics.Capture.GraphicsCaptureItem";
                hr = WindowsCreateString(itemClass, itemClass.Length, out hItemClass);
                if (hr != S_OK) return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("WindowsCreateString(Item) failed", hr));

                Guid iidInterop = IID_IGraphicsCaptureItemInterop;
                hr = RoGetActivationFactory(hItemClass, ref iidInterop, out itemInterop);
                if (hr != S_OK || itemInterop == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, "UNAVAILABLE_ON_THIS_HOST", FormatHr("RoGetActivationFactory(IGraphicsCaptureItemInterop) failed", hr));

                Guid iidItem = IID_IGraphicsCaptureItem;
                CreateForWindowFn createForWin = GetVtableDelegate<CreateForWindowFn>(itemInterop, 3);
                hr = createForWin(itemInterop, hwnd, ref iidItem, out captureItem);
                if (hr != S_OK || captureItem == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, ErrorCodes.PROTECTED_UNAVAILABLE, FormatHr("WGC CreateForWindow rejected target", hr));

                // IGraphicsCaptureItem vtable: IInspectable(0..5), get_DisplayName(6), get_Size(7)
                GetItemSizeFn getSize = GetVtableDelegate<GetItemSizeFn>(captureItem, 7);
                SizeInt32 itemSize;
                hr = getSize(captureItem, out itemSize);
                if (hr != S_OK || itemSize.Width <= 0 || itemSize.Height <= 0)
                    return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, ErrorCodes.PROTECTED_UNAVAILABLE, "WGC item reported empty dimensions.");

                long pixels, bytes;
                string budgetErr;
                if (!GeometryMath.TryComputePixelBytes(itemSize.Width, itemSize.Height, 4, ResourceBudgets.MaxDecodedPixels, ResourceBudgets.MaxDecodedBytes, out pixels, out bytes, out budgetErr))
                    return IsolatedCaptureResult.Failure(ErrorCodes.LIMIT_EXCEEDED, null, budgetErr);

                // 3. Create free-threaded Direct3D11CaptureFramePool and GraphicsCaptureSession
                string poolClass = "Windows.Graphics.Capture.Direct3D11CaptureFramePool";
                hr = WindowsCreateString(poolClass, poolClass.Length, out hPoolClass);
                if (hr != S_OK) return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("WindowsCreateString(Pool) failed", hr));

                Guid iidPoolStatics = IID_IDirect3D11CaptureFramePoolStatics2;
                hr = RoGetActivationFactory(hPoolClass, ref iidPoolStatics, out poolStatics);
                if (hr != S_OK || poolStatics == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, "UNAVAILABLE_ON_THIS_HOST", FormatHr("WGC FramePoolStatics2 unavailable", hr));

                // IDirect3D11CaptureFramePoolStatics2::CreateFreeThreaded at slot 6
                CreateFreeThreadedPoolFn createPool = GetVtableDelegate<CreateFreeThreadedPoolFn>(poolStatics, 6);
                hr = createPool(poolStatics, winrtDevice, DirectXPixelFormat_B8G8R8A8UIntNormalized, 1, itemSize, out framePool);
                if (hr != S_OK || framePool == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("CreateFreeThreaded failed", hr));

                // IDirect3D11CaptureFramePool: Recreate(6), TryGetNextFrame(7), add_FrameArrived(8), remove_FrameArrived(9), CreateCaptureSession(10)
                CreateCaptureSessionFn createSession = GetVtableDelegate<CreateCaptureSessionFn>(framePool, 10);
                hr = createSession(framePool, captureItem, out session);
                if (hr != S_OK || session == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("CreateCaptureSession failed", hr));

                // IGraphicsCaptureSession::StartCapture at slot 6
                StartCaptureFn startCap = GetVtableDelegate<StartCaptureFn>(session, 6);
                hr = startCap(session);
                if (hr != S_OK)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("StartCapture failed", hr));

                TryGetNextFrameFn tryNext = GetVtableDelegate<TryGetNextFrameFn>(framePool, 7);
                DateTime deadline = DateTime.UtcNow.AddMilliseconds(maxWait);
                while (DateTime.UtcNow < deadline)
                {
                    hr = tryNext(framePool, out frame);
                    if (hr == S_OK && frame != IntPtr.Zero) break;
                    Thread.Sleep(15);
                }

                if (frame == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, ErrorCodes.TIMEOUT, "Timed out waiting for isolated WGC frame.");

                // 4. Read back GPU texture via staging texture into clean 32bppArgb Bitmap
                // IDirect3D11CaptureFrame::get_Surface at slot 6
                GetFrameSurfaceFn getSurface = GetVtableDelegate<GetFrameSurfaceFn>(frame, 6);
                hr = getSurface(frame, out surface);
                if (hr != S_OK || surface == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("get_Surface failed", hr));

                Guid iidAccess = IID_IDirect3DDxgiInterfaceAccess;
                hr = Marshal.QueryInterface(surface, ref iidAccess, out dxgiAccess);
                if (hr != S_OK || dxgiAccess == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("QueryInterface(IDirect3DDxgiInterfaceAccess) failed", hr));

                Guid iidTex = IID_ID3D11Texture2D;
                GetDxgiInterfaceFn getDxgi = GetVtableDelegate<GetDxgiInterfaceFn>(dxgiAccess, 3);
                hr = getDxgi(dxgiAccess, ref iidTex, out gpuTex);
                if (hr != S_OK || gpuTex == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("GetInterface(ID3D11Texture2D) failed", hr));

                // ID3D11Texture2D::GetDesc at slot 10
                GetTextureDescFn getDesc = GetVtableDelegate<GetTextureDescFn>(gpuTex, 10);
                D3D11_TEXTURE2D_DESC desc;
                getDesc(gpuTex, out desc);

                D3D11_TEXTURE2D_DESC stageDesc = desc;
                stageDesc.Usage = D3D11_USAGE_STAGING;
                stageDesc.BindFlags = 0;
                stageDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
                stageDesc.MiscFlags = 0;
                stageDesc.MipLevels = 1;
                stageDesc.ArraySize = 1;

                // ID3D11Device::CreateTexture2D at slot 5
                CreateTexture2DFn createTex = GetVtableDelegate<CreateTexture2DFn>(d3dDevice, 5);
                hr = createTex(d3dDevice, ref stageDesc, IntPtr.Zero, out stagingTex);
                if (hr != S_OK || stagingTex == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("CreateTexture2D(staging) failed", hr));

                // ID3D11DeviceContext::CopyResource at slot 47, Map at slot 14, Unmap at slot 15
                CopyResourceFn copyRes = GetVtableDelegate<CopyResourceFn>(d3dContext, 47);
                copyRes(d3dContext, stagingTex, gpuTex);

                MapResourceFn mapRes = GetVtableDelegate<MapResourceFn>(d3dContext, 14);
                UnmapResourceFn unmapRes = GetVtableDelegate<UnmapResourceFn>(d3dContext, 15);
                D3D11_MAPPED_SUBRESOURCE mapped;
                hr = mapRes(d3dContext, stagingTex, 0, D3D11_MAP_READ, 0, out mapped);
                if (hr != S_OK || mapped.pData == IntPtr.Zero)
                    return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, FormatHr("ID3D11DeviceContext::Map failed", hr));

                int w = (int)desc.Width;
                int h = (int)desc.Height;
                Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                try
                {
                    BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        int rowBytes = w * 4;
                        byte[] lineBuf = new byte[rowBytes];
                        for (int y = 0; y < h; y++)
                        {
                            IntPtr srcRow = new IntPtr(mapped.pData.ToInt64() + (long)y * mapped.RowPitch);
                            IntPtr dstRow = new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride);
                            Marshal.Copy(srcRow, lineBuf, 0, rowBytes);
                            Marshal.Copy(lineBuf, 0, dstRow, rowBytes);
                        }
                    }
                    finally
                    {
                        bmp.UnlockBits(bd);
                    }
                }
                catch
                {
                    bmp.Dispose();
                    throw;
                }
                finally
                {
                    unmapRes(d3dContext, stagingTex, 0);
                }

                IsolatedCaptureResult ok = new IsolatedCaptureResult();
                ok.Ok = true;
                ok.Code = ErrorCodes.OK;
                ok.Message = "Captured isolated window frame via Windows.Graphics.Capture.";
                ok.Image = bmp;
                ok.TrulyIsolated = true;
                ok.TransparentMarginApplied = false;
                ok.Transform = new SourceToOutputTransform(0, 0, 1.0, 1.0, w, h, w, h);
                return ok;
            }
            catch (DllNotFoundException ex)
            {
                return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, "UNAVAILABLE_ON_THIS_HOST", "Native WGC/D3D11 DLL unavailable: " + ex.Message);
            }
            catch (EntryPointNotFoundException ex)
            {
                return IsolatedCaptureResult.Failure(ErrorCodes.UNSUPPORTED_FEATURE, "UNAVAILABLE_ON_THIS_HOST", "Native WGC/D3D11 entry point unavailable: " + ex.Message);
            }
            catch (Exception ex)
            {
                return IsolatedCaptureResult.Failure(ErrorCodes.INTERNAL_ERROR, null, "WGC capture failed: " + ex.Message);
            }
            finally
            {
                SafeRelease(ref stagingTex);
                SafeRelease(ref gpuTex);
                SafeRelease(ref dxgiAccess);
                SafeRelease(ref surface);
                SafeCloseAndRelease(ref frame);
                SafeCloseAndRelease(ref session);
                SafeCloseAndRelease(ref framePool);
                SafeRelease(ref poolStatics);
                SafeDeleteHString(ref hPoolClass);
                SafeRelease(ref captureItem);
                SafeRelease(ref itemInterop);
                SafeDeleteHString(ref hItemClass);
                SafeRelease(ref winrtDevice);
                SafeRelease(ref dxgiDevice);
                SafeRelease(ref d3dContext);
                SafeRelease(ref d3dDevice);
                if (shouldUninit) { try { RoUninitialize(); } catch { } }
            }
        }

        private static TDelegate GetVtableDelegate<TDelegate>(IntPtr comPtr, int slotIndex) where TDelegate : class
        {
            IntPtr vtable = Marshal.ReadIntPtr(comPtr);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtable, slotIndex * IntPtr.Size);
            return (TDelegate)(object)Marshal.GetDelegateForFunctionPointer(fnPtr, typeof(TDelegate));
        }

        private static void SafeCloseAndRelease(ref IntPtr ptr)
        {
            if (ptr == IntPtr.Zero) return;
            try
            {
                // IClosable {30D5A829-7FA4-4026-83BB-D75BAE4EA99E} Close at slot 6
                Guid iidClosable = new Guid("30D5A829-7FA4-4026-83BB-D75BAE4EA99E");
                IntPtr closable;
                if (Marshal.QueryInterface(ptr, ref iidClosable, out closable) == S_OK && closable != IntPtr.Zero)
                {
                    try { GetVtableDelegate<CloseClosableFn>(closable, 6)(closable); }
                    finally { Marshal.Release(closable); }
                }
            }
            catch { }
            SafeRelease(ref ptr);
        }

        private static void SafeRelease(ref IntPtr ptr)
        {
            if (ptr != IntPtr.Zero)
            {
                try { Marshal.Release(ptr); } catch { }
                ptr = IntPtr.Zero;
            }
        }

        private static void SafeDeleteHString(ref IntPtr hstr)
        {
            if (hstr != IntPtr.Zero)
            {
                try { WindowsDeleteString(hstr); } catch { }
                hstr = IntPtr.Zero;
            }
        }

        private static string FormatHr(string prefix, int hr)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} (HRESULT 0x{1:X8}).", prefix, hr);
        }

        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out uint dwAffinity);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetWindowAttributeInt(IntPtr hwnd, int attr, out int val, int cb);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] private static extern int DwmGetWindowAttributeRect(IntPtr hwnd, int attr, out RECT val, int cb);

        [DllImport("d3d11.dll")]
        private static extern int D3D11CreateDevice(
            IntPtr pAdapter, uint driverType, IntPtr software, uint flags,
            IntPtr pFeatureLevels, uint featureLevels, uint sdkVersion,
            out IntPtr ppDevice, out uint pFeatureLevel, out IntPtr ppImmediateContext);

        [DllImport("d3d11.dll")]
        private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

        [DllImport("combase.dll")] private static extern int RoInitialize(int initType);
        [DllImport("combase.dll")] private static extern void RoUninitialize();
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string s, int len, out IntPtr hstr);
        [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr hstr);
        [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    }
}
