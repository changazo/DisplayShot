using System;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    public sealed class ClipboardWriteResult
    {
        public bool Ok { get; set; }
        public string Code { get; set; }
        public string Message { get; set; }
        public int Attempts { get; set; }
        public string Mode { get; set; }
        public string WrittenPath { get; set; }
    }

    public static class ClipboardService
    {
        public static ClipboardWriteResult WriteImage(Bitmap bmp, int maxRetries = 10, int retryDelayMs = 50)
        {
            if (bmp == null)
            {
                return InvalidArgument("image", null, "Bitmap cannot be null.");
            }

            try
            {
                if (bmp.Width <= 0 || bmp.Height <= 0)
                {
                    return InvalidArgument("image", null, "Bitmap dimensions must be positive.");
                }
            }
            catch (Exception ex)
            {
                return InvalidArgument("image", null, "Bitmap is invalid or disposed: " + ex.Message);
            }

            return ExecuteStaWithRetry(
                "image",
                null,
                maxRetries,
                retryDelayMs,
                delegate()
                {
                    Clipboard.SetImage(bmp);
                });
        }

        public static ClipboardWriteResult WriteFileDrop(string localFilePath, int maxRetries = 10, int retryDelayMs = 50)
        {
            string resolvedPath;
            string error;
            if (!PathSafety.TryResolveLocalPath(localFilePath, out resolvedPath, out error))
            {
                return InvalidArgument("file", null, error);
            }

            if (Directory.Exists(resolvedPath))
            {
                return InvalidArgument("file", resolvedPath, "Target path is a directory, not a file: " + resolvedPath);
            }

            if (!File.Exists(resolvedPath))
            {
                return InvalidArgument("file", resolvedPath, "Local file does not exist: " + resolvedPath);
            }

            return ExecuteStaWithRetry(
                "file",
                resolvedPath,
                maxRetries,
                retryDelayMs,
                delegate()
                {
                    StringCollection files = new StringCollection();
                    files.Add(resolvedPath);
                    Clipboard.SetFileDropList(files);
                });
        }

        public static ClipboardWriteResult WritePathText(string localFilePath, PathQuoteStyle quoteStyle, int maxRetries = 10, int retryDelayMs = 50)
        {
            string mode = ModeForQuoteStyle(quoteStyle);
            string resolvedPath;
            string error;
            if (!PathSafety.TryResolveLocalPath(localFilePath, out resolvedPath, out error))
            {
                return InvalidArgument(mode, null, error);
            }

            string formatted;
            try
            {
                formatted = ClipboardFormatting.FormatPathForShell(resolvedPath, quoteStyle);
            }
            catch (Exception ex)
            {
                return InvalidArgument(mode, resolvedPath, ex.Message);
            }

            return ExecuteStaWithRetry(
                mode,
                resolvedPath,
                maxRetries,
                retryDelayMs,
                delegate()
                {
                    Clipboard.SetText(formatted, TextDataFormat.UnicodeText);
                });
        }

        public static ClipboardWriteResult WriteText(string text, int maxRetries = 10, int retryDelayMs = 50)
        {
            if (text == null)
            {
                return InvalidArgument("text", null, "Text cannot be null.");
            }
            return ExecuteStaWithRetry(
                "text",
                null,
                maxRetries,
                retryDelayMs,
                delegate()
                {
                    Clipboard.SetText(text, TextDataFormat.UnicodeText);
                });
        }

        static string ModeForQuoteStyle(PathQuoteStyle quoteStyle)
        {
            switch (quoteStyle)
            {
                case PathQuoteStyle.PowerShell: return "path_powershell";
                case PathQuoteStyle.Cmd: return "path_cmd";
                case PathQuoteStyle.Posix: return "path_posix";
                default: return "path";
            }
        }

        static ClipboardWriteResult InvalidArgument(string mode, string writtenPath, string message)
        {
            return new ClipboardWriteResult
            {
                Ok = false,
                Code = "INVALID_ARGUMENT",
                Message = message ?? "Invalid clipboard argument.",
                Attempts = 0,
                Mode = mode,
                WrittenPath = writtenPath
            };
        }

        static ClipboardWriteResult ExecuteStaWithRetry(
            string mode,
            string writtenPath,
            int maxRetries,
            int retryDelayMs,
            ThreadStart writeAction)
        {
            int attemptsLimit = maxRetries < 1 ? 1 : maxRetries;
            int delayMs = retryDelayMs < 0 ? 0 : retryDelayMs;

            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                return RunRetryLoop(mode, writtenPath, attemptsLimit, delayMs, writeAction);
            }

            ClipboardWriteResult result = null;
            Thread staThread = new Thread(delegate()
            {
                result = RunRetryLoop(mode, writtenPath, attemptsLimit, delayMs, writeAction);
            });
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.IsBackground = true;
            staThread.Start();
            staThread.Join();

            if (result == null)
            {
                return new ClipboardWriteResult
                {
                    Ok = false,
                    Code = "CLIPBOARD_BUSY",
                    Message = "STA clipboard operation did not complete.",
                    Attempts = 0,
                    Mode = mode,
                    WrittenPath = writtenPath
                };
            }

            return result;
        }

        static ClipboardWriteResult RunRetryLoop(
            string mode,
            string writtenPath,
            int maxRetries,
            int retryDelayMs,
            ThreadStart writeAction)
        {
            uint initialSequence = SafeGetClipboardSequenceNumber();
            string lastError = null;

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                if (attempt > 1 && initialSequence != 0)
                {
                    uint currentSequence = SafeGetClipboardSequenceNumber();
                    if (currentSequence != 0 && currentSequence != initialSequence)
                    {
                        return new ClipboardWriteResult
                        {
                            Ok = false,
                            Code = "CLIPBOARD_BUSY",
                            Message = "Clipboard was updated by another application during retry; stopped to avoid overwriting newer contents.",
                            Attempts = attempt - 1,
                            Mode = mode,
                            WrittenPath = writtenPath
                        };
                    }
                }

                try
                {
                    writeAction();
                    return new ClipboardWriteResult
                    {
                        Ok = true,
                        Code = "OK",
                        Message = "Clipboard updated.",
                        Attempts = attempt,
                        Mode = mode,
                        WrittenPath = writtenPath
                    };
                }
                catch (ExternalException ex)
                {
                    lastError = ex.Message;
                }
                catch (ThreadStateException ex)
                {
                    return new ClipboardWriteResult
                    {
                        Ok = false,
                        Code = "CLIPBOARD_BUSY",
                        Message = "Clipboard requires STA thread: " + ex.Message,
                        Attempts = attempt,
                        Mode = mode,
                        WrittenPath = writtenPath
                    };
                }

                if (attempt < maxRetries && retryDelayMs > 0)
                {
                    Thread.Sleep(retryDelayMs);
                }
            }

            return new ClipboardWriteResult
            {
                Ok = false,
                Code = "CLIPBOARD_BUSY",
                Message = string.IsNullOrEmpty(lastError)
                    ? "Clipboard remained busy after " + maxRetries + " attempts."
                    : "Clipboard remained busy after " + maxRetries + " attempts: " + lastError,
                Attempts = maxRetries,
                Mode = mode,
                WrittenPath = writtenPath
            };
        }

        static uint SafeGetClipboardSequenceNumber()
        {
            try
            {
                return GetClipboardSequenceNumber();
            }
            catch (DllNotFoundException)
            {
                return 0;
            }
            catch (EntryPointNotFoundException)
            {
                return 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        [DllImport("user32.dll")]
        static extern uint GetClipboardSequenceNumber();
    }
}
