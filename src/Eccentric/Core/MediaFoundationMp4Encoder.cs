using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    /// <summary>
    /// Native Windows Media Foundation IMFSinkWriter H.264 MP4 video-only encoder (REC-02, P-05, R-36).
    /// Implemented via pure C# 5 COM vtable delegates with zero SDK or third-party DLL dependencies.
    /// Uses MFSTARTUP_NOSOCKET to guarantee zero socket initialization (P-07). Zero audio streams.
    /// Fails closed cleanly with UNAVAILABLE_ON_THIS_HOST on non-Windows hosts or Windows N editions
    /// lacking the H.264 MFT (calling code falls back to vetted offline media_mp4 pack or GIF89a).
    /// Note: Real H.264 MFT encoding requires Windows 10/11 hardware verification (PENDING_WINDOWS).
    /// </summary>
    public static class MediaFoundationMp4Encoder
    {
        private const int S_OK = 0;
        private const uint MF_VERSION = 0x00020070;
        private const uint MFSTARTUP_NOSOCKET = 1;
        private const int MFVideoInterlace_Progressive = 2;

        private static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MF_MT_AVG_BITRATE = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
        private static readonly Guid MF_MT_INTERLACE_MODE = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
        private static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid MF_MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        private static readonly Guid MF_MT_PIXEL_ASPECT_RATIO = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
        private static readonly Guid MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS = new Guid("a634a91c-822b-41b9-a494-4de4643612b0");

        private static readonly Guid MFMediaType_Video = new Guid("73646976-0000-0010-8000-00aa00389b71");
        private static readonly Guid MFVideoFormat_H264 = new Guid("34363248-0000-0010-8000-00aa00389b71");
        private static readonly Guid MFVideoFormat_RGB32 = new Guid("00000016-0000-0010-8000-00aa00389b71");

        // IMFAttributes vtable slots: SetUINT32(21), SetUINT64(22), SetGUID(24)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetUint32Fn(IntPtr attrs, ref Guid key, uint val);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetUint64Fn(IntPtr attrs, ref Guid key, ulong val);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetGuidFn(IntPtr attrs, ref Guid key, ref Guid val);

        // IMFSinkWriter vtable slots: AddStream(3), SetInputMediaType(4), BeginWriting(5), WriteSample(6), Finalize(11)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AddStreamFn(IntPtr writer, IntPtr targetMediaType, out uint streamIndex);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetInputMediaTypeFn(IntPtr writer, uint streamIndex, IntPtr inputMediaType, IntPtr encodingParams);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int BeginWritingFn(IntPtr writer);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int WriteSampleFn(IntPtr writer, uint streamIndex, IntPtr sample);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FinalizeFn(IntPtr writer);

        // IMFMediaBuffer vtable slots: Lock(3), Unlock(4), SetCurrentLength(6)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int BufferLockFn(IntPtr buf, out IntPtr data, out uint maxLen, out uint curLen);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int BufferUnlockFn(IntPtr buf);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int BufferSetCurrentLengthFn(IntPtr buf, uint curLen);

        // IMFSample vtable slots (inherits IMFAttributes: 0..32):
        // GetSampleFlags(33), SetSampleFlags(34), GetSampleTime(35), SetSampleTime(36),
        // GetSampleDuration(37), SetSampleDuration(38), GetBufferCount(39), GetBufferByIndex(40),
        // ConvertToContiguousBuffer(41), AddBuffer(42)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetSampleTimeFn(IntPtr sample, long hnsTime);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetSampleDurationFn(IntPtr sample, long hnsDuration);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int AddBufferFn(IntPtr sample, IntPtr buffer);

        public static bool TryEncodeFromFrameFiles(
            IList<string> framePngPaths,
            int fps,
            string outputPath,
            bool allowOverwrite,
            RecordingBudget budget,
            out ArtifactReceipt receipt,
            out RecordingMetrics metrics,
            out string code,
            out string error)
        {
            receipt = null;
            metrics = new RecordingMetrics();
            if (budget == null) budget = new RecordingBudget();

            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                error = "Native Windows Media Foundation MP4 encoding requires Windows 10/11 (supply a vetted offline media_mp4 pack or use built-in GIF89a).";
                return false;
            }
            if (framePngPaths == null || framePngPaths.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "No input frame files provided.";
                return false;
            }
            if (fps < budget.MinFps || fps > budget.MaxFps)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "FPS out of supported budget range.";
                return false;
            }
            if (File.Exists(outputPath) && !allowOverwrite)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Output MP4 already exists and overwrite is disabled.";
                return false;
            }

            ImageHeaderInfo firstHdr;
            if (!ImageFileCodec.TryInspectHeader(framePngPaths[0], out firstHdr, out code, out error))
                return false;

            int srcW = firstHdr.WidthPx;
            int srcH = firstHdr.HeightPx;
            int evenW = (srcW % 2 == 0) ? srcW : srcW + 1;
            int evenH = (srcH % 2 == 0) ? srcH : srcH + 1;
            if (evenW > budget.MaxWidthPx || evenH > budget.MaxHeightPx)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Frame dimensions exceed recording budget.";
                return false;
            }

            string tempOut = outputPath + ".ds_mf_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4";
            bool mfStarted = false;
            IntPtr writerAttrs = IntPtr.Zero;
            IntPtr sinkWriter = IntPtr.Zero;
            IntPtr outType = IntPtr.Zero;
            IntPtr inType = IntPtr.Zero;

            try
            {
                int hr = MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET);
                if (hr != S_OK)
                {
                    code = ErrorCodes.UNSUPPORTED_FEATURE;
                    error = FormatHr("Media Foundation MFStartup failed (Windows N edition may require Media Feature Pack or vetted media_mp4 pack)", hr);
                    return false;
                }
                mfStarted = true;

                hr = MFCreateAttributes(out writerAttrs, 1);
                if (hr == S_OK && writerAttrs != IntPtr.Zero)
                {
                    Guid hwKey = MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS;
                    GetVtableDelegate<SetUint32Fn>(writerAttrs, 21)(writerAttrs, ref hwKey, 1u);
                }

                hr = MFCreateSinkWriterFromURL(tempOut, IntPtr.Zero, writerAttrs, out sinkWriter);
                if (hr != S_OK || sinkWriter == IntPtr.Zero)
                {
                    code = ErrorCodes.UNSUPPORTED_FEATURE;
                    error = FormatHr("MFCreateSinkWriterFromURL failed", hr);
                    return false;
                }

                hr = MFCreateMediaType(out outType);
                if (hr != S_OK || outType == IntPtr.Zero) { code = ErrorCodes.INTERNAL_ERROR; error = FormatHr("MFCreateMediaType(out) failed", hr); return false; }
                ConfigureMediaType(outType, MFVideoFormat_H264, (uint)evenW, (uint)evenH, (uint)fps, (uint)Math.Max(800000, Math.Min(8000000, (long)evenW * evenH * fps / 4)));

                uint streamIdx;
                hr = GetVtableDelegate<AddStreamFn>(sinkWriter, 3)(sinkWriter, outType, out streamIdx);
                if (hr != S_OK)
                {
                    code = ErrorCodes.UNSUPPORTED_FEATURE;
                    error = FormatHr("H.264 Media Foundation stream rejected on this host (likely Windows N edition without H.264 codec)", hr);
                    return false;
                }

                hr = MFCreateMediaType(out inType);
                if (hr != S_OK || inType == IntPtr.Zero) { code = ErrorCodes.INTERNAL_ERROR; error = FormatHr("MFCreateMediaType(in) failed", hr); return false; }
                ConfigureMediaType(inType, MFVideoFormat_RGB32, (uint)evenW, (uint)evenH, (uint)fps, 0u);

                hr = GetVtableDelegate<SetInputMediaTypeFn>(sinkWriter, 4)(sinkWriter, streamIdx, inType, IntPtr.Zero);
                if (hr != S_OK)
                {
                    code = ErrorCodes.UNSUPPORTED_FEATURE;
                    error = FormatHr("Media Foundation SetInputMediaType(RGB32->H264) unavailable on this host", hr);
                    return false;
                }

                hr = GetVtableDelegate<BeginWritingFn>(sinkWriter, 5)(sinkWriter);
                if (hr != S_OK) { code = ErrorCodes.INTERNAL_ERROR; error = FormatHr("IMFSinkWriter::BeginWriting failed", hr); return false; }

                long frameDur100ns = 10000000L / fps;
                WriteSampleFn writeSample = GetVtableDelegate<WriteSampleFn>(sinkWriter, 6);

                for (int i = 0; i < framePngPaths.Count; i++)
                {
                    Bitmap loaded;
                    ImageHeaderInfo hdr;
                    if (!ImageFileCodec.TryLoadBitmapBounded(framePngPaths[i], out loaded, out hdr, out code, out error))
                        return false;
                    try
                    {
                        hr = WriteBitmapFrame(writeSample, sinkWriter, streamIdx, loaded, evenW, evenH, i * frameDur100ns, frameDur100ns);
                        if (hr != S_OK)
                        {
                            code = ErrorCodes.INTERNAL_ERROR;
                            error = FormatHr("IMFSinkWriter::WriteSample failed on frame " + i, hr);
                            return false;
                        }
                    }
                    finally
                    {
                        loaded.Dispose();
                    }
                }

                hr = GetVtableDelegate<FinalizeFn>(sinkWriter, 11)(sinkWriter);
                if (hr != S_OK || !File.Exists(tempOut))
                {
                    code = ErrorCodes.INTERNAL_ERROR;
                    error = FormatHr("IMFSinkWriter::Finalize failed", hr);
                    return false;
                }

                byte[] mp4Bytes = File.ReadAllBytes(tempOut);
                if (mp4Bytes.Length > budget.MaxOutputBytes)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "Encoded MP4 exceeds max output size budget.";
                    return false;
                }

                string wErr;
                if (!PathSafety.AtomicWriteBytes(outputPath, mp4Bytes, allowOverwrite, out wErr))
                {
                    code = ErrorCodes.IO_ERROR; error = wErr; return false;
                }

                metrics.CapturedFrames = framePngPaths.Count;
                metrics.TargetFps = fps;
                metrics.EffectiveFps = fps;
                metrics.TotalDurationMs = (long)Math.Round(framePngPaths.Count * 1000.0 / fps);
                metrics.StopReason = "completed_media_foundation";
                metrics.Reencoded = true;

                receipt = new ArtifactReceipt();
                receipt.ArtifactId = "mp4_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                receipt.Kind = "recording_mp4";
                receipt.MimeType = "video/mp4";
                receipt.Path = outputPath;
                receipt.WidthPx = evenW;
                receipt.HeightPx = evenH;
                receipt.Bytes = mp4Bytes.Length;
                receipt.Sha256 = CryptoHash.Sha256Hex(mp4Bytes);
                receipt.Ownership = "user_export";
                receipt.DisclosureMode = "metadata_ref";

                code = ErrorCodes.OK;
                error = null;
                return true;
            }
            catch (DllNotFoundException ex)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                error = "Media Foundation DLL unavailable on this host: " + ex.Message;
                return false;
            }
            catch (EntryPointNotFoundException ex)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                error = "Media Foundation entry point unavailable: " + ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                code = ErrorCodes.INTERNAL_ERROR;
                error = "Native Media Foundation encoding failed: " + ex.Message;
                return false;
            }
            finally
            {
                SafeRelease(ref inType);
                SafeRelease(ref outType);
                SafeRelease(ref sinkWriter);
                SafeRelease(ref writerAttrs);
                if (mfStarted) { try { MFShutdown(); } catch { } }
                try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { }
            }
        }

        private static void ConfigureMediaType(IntPtr mediaType, Guid subtype, uint width, uint height, uint fps, uint avgBitrate)
        {
            SetGuidFn setGuid = GetVtableDelegate<SetGuidFn>(mediaType, 24);
            SetUint32Fn setU32 = GetVtableDelegate<SetUint32Fn>(mediaType, 21);
            SetUint64Fn setU64 = GetVtableDelegate<SetUint64Fn>(mediaType, 22);

            Guid kMajor = MF_MT_MAJOR_TYPE; Guid vMajor = MFMediaType_Video; setGuid(mediaType, ref kMajor, ref vMajor);
            Guid kSub = MF_MT_SUBTYPE; Guid vSub = subtype; setGuid(mediaType, ref kSub, ref vSub);
            Guid kInterlace = MF_MT_INTERLACE_MODE; setU32(mediaType, ref kInterlace, (uint)MFVideoInterlace_Progressive);
            Guid kSize = MF_MT_FRAME_SIZE; setU64(mediaType, ref kSize, PackSize(width, height));
            Guid kRate = MF_MT_FRAME_RATE; setU64(mediaType, ref kRate, PackSize(fps, 1u));
            Guid kPar = MF_MT_PIXEL_ASPECT_RATIO; setU64(mediaType, ref kPar, PackSize(1u, 1u));
            if (avgBitrate > 0)
            {
                Guid kBr = MF_MT_AVG_BITRATE; setU32(mediaType, ref kBr, avgBitrate);
            }
        }

        private static int WriteBitmapFrame(
            WriteSampleFn writeSample,
            IntPtr sinkWriter,
            uint streamIdx,
            Bitmap src,
            int evenW,
            int evenH,
            long sampleTime,
            long sampleDuration)
        {
            int stride = evenW * 4;
            uint bufLen = (uint)(stride * evenH);
            IntPtr buffer = IntPtr.Zero;
            IntPtr sample = IntPtr.Zero;
            Bitmap padded = null;
            try
            {
                Bitmap frameBmp = src;
                if (src.Width != evenW || src.Height != evenH || src.PixelFormat != PixelFormat.Format32bppArgb)
                {
                    padded = new Bitmap(evenW, evenH, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(padded))
                    {
                        g.Clear(Color.Black);
                        g.DrawImage(src, 0, 0, src.Width, src.Height);
                    }
                    frameBmp = padded;
                }

                int hr = MFCreateMemoryBuffer(bufLen, out buffer);
                if (hr != S_OK || buffer == IntPtr.Zero) return hr;

                IntPtr dstPtr;
                uint maxLen, curLen;
                hr = GetVtableDelegate<BufferLockFn>(buffer, 3)(buffer, out dstPtr, out maxLen, out curLen);
                if (hr != S_OK) return hr;
                try
                {
                    BitmapData bd = frameBmp.LockBits(new Rectangle(0, 0, evenW, evenH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        // MFVideoFormat_RGB32 expects bottom-up scanlines by default
                        byte[] row = new byte[stride];
                        for (int y = 0; y < evenH; y++)
                        {
                            IntPtr srcRow = new IntPtr(bd.Scan0.ToInt64() + (long)(evenH - 1 - y) * bd.Stride);
                            IntPtr dstRow = new IntPtr(dstPtr.ToInt64() + (long)y * stride);
                            Marshal.Copy(srcRow, row, 0, stride);
                            Marshal.Copy(row, 0, dstRow, stride);
                        }
                    }
                    finally
                    {
                        frameBmp.UnlockBits(bd);
                    }
                }
                finally
                {
                    GetVtableDelegate<BufferUnlockFn>(buffer, 4)(buffer);
                }

                hr = GetVtableDelegate<BufferSetCurrentLengthFn>(buffer, 6)(buffer, bufLen);
                if (hr != S_OK) return hr;

                hr = MFCreateSample(out sample);
                if (hr != S_OK || sample == IntPtr.Zero) return hr;

                hr = GetVtableDelegate<AddBufferFn>(sample, 42)(sample, buffer);
                if (hr != S_OK) return hr;
                GetVtableDelegate<SetSampleTimeFn>(sample, 36)(sample, sampleTime);
                GetVtableDelegate<SetSampleDurationFn>(sample, 38)(sample, sampleDuration);

                return writeSample(sinkWriter, streamIdx, sample);
            }
            finally
            {
                if (padded != null) padded.Dispose();
                SafeRelease(ref sample);
                SafeRelease(ref buffer);
            }
        }

        private static ulong PackSize(uint high, uint low)
        {
            return ((ulong)high << 32) | (ulong)low;
        }

        private static TDelegate GetVtableDelegate<TDelegate>(IntPtr comPtr, int slotIndex) where TDelegate : class
        {
            IntPtr vtable = Marshal.ReadIntPtr(comPtr);
            IntPtr fnPtr = Marshal.ReadIntPtr(vtable, slotIndex * IntPtr.Size);
            return (TDelegate)(object)Marshal.GetDelegateForFunctionPointer(fnPtr, typeof(TDelegate));
        }

        private static void SafeRelease(ref IntPtr ptr)
        {
            if (ptr != IntPtr.Zero)
            {
                try { Marshal.Release(ptr); } catch { }
                ptr = IntPtr.Zero;
            }
        }

        private static string FormatHr(string prefix, int hr)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} (HRESULT 0x{1:X8}).", prefix, hr);
        }

        [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint dwFlags);
        [DllImport("mfplat.dll")] private static extern int MFShutdown();
        [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr ppMFAttributes, uint cInitialSize);
        [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr ppMFType);
        [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IntPtr ppBuffer);
        [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr ppIMFSample);

        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
        private static extern int MFCreateSinkWriterFromURL(string pwszOutputURL, IntPtr pByteStream, IntPtr pAttributes, out IntPtr ppSinkWriter);
    }
}
