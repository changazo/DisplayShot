using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public enum ScrollAxis
    {
        Vertical = 1,
        Horizontal = 2
    }

    public enum ScrollFrameDecision
    {
        BaseFrame = 0,
        Accepted = 1,
        DuplicateSkipped = 2,
        RejectedNoOverlap = 3,
        RejectedAmbiguousRepeating = 4,
        RejectedDimensionMismatch = 5,
        RejectedBudgetExceeded = 6,
        RevisitedOverlapSkipped = 7
    }

    public sealed class ScrollBudget
    {
        public int MaxFrames = 64;
        public int MaxOutputLengthPx = 24000;
        public long MaxOutputBytes = 128L * 1024 * 1024;
        public int MaxDurationSeconds = 60;
        public double MaxAcceptMae = 14.0;
        public double AmbiguityMarginMae = 3.5;
        public double DuplicateMaeThreshold = 1.5;
        public int MinShiftPx = 4;
        public int MinOverlapPx = 16;
    }

    public sealed class ScrollFrameRecord
    {
        public int FrameIndex;
        public ScrollFrameDecision Decision;
        public int ShiftPx;
        public double BestMae;
        public double SecondBestMae;
        public double Confidence;
        public int StickyLeadPx;
        public int StickyTrailPx;
        public string Reason;

        public JsonValue ToJson()
        {
            JsonValue o = JsonValue.Object();
            o.Set("frameIndex", JsonValue.FromInt(FrameIndex));
            o.Set("decision", JsonValue.FromString(Decision.ToString()));
            o.Set("shiftPx", JsonValue.FromInt(ShiftPx));
            o.Set("bestMae", JsonValue.FromDouble(Math.Round(BestMae, 3)));
            o.Set("secondBestMae", JsonValue.FromDouble(Math.Round(SecondBestMae, 3)));
            o.Set("confidence", JsonValue.FromDouble(Math.Round(Confidence, 3)));
            o.Set("stickyLeadPx", JsonValue.FromInt(StickyLeadPx));
            o.Set("stickyTrailPx", JsonValue.FromInt(StickyTrailPx));
            o.Set("reason", JsonValue.FromString(Reason ?? ""));
            return o;
        }
    }

    public sealed class ScrollStitchResult : IDisposable
    {
        public Bitmap StitchedImage;
        public ScrollAxis Axis;
        public string Status; // "completed", "partial", "abstained"
        public bool IsPartial;
        public bool Abstained;
        public int OutputWidthPx;
        public int OutputHeightPx;
        public int AcceptedFrameCount;
        public int RejectedFrameCount;
        public int DuplicateFrameCount;
        public int StickyLeadPx;
        public int StickyTrailPx;
        public double MeanSeamMae;
        public List<ScrollFrameRecord> FrameLog = new List<ScrollFrameRecord>();
        public List<string> Warnings = new List<string>();

        public void Dispose()
        {
            if (StitchedImage != null)
            {
                StitchedImage.Dispose();
                StitchedImage = null;
            }
        }
    }

    /// <summary>
    /// Pure deterministic vertical and horizontal scrolling screenshot stitcher (CAP-08, CAP-09).
    /// Detects stationary header/footer/sidebar bands, rejects disjoint/no-overlap and ambiguous
    /// repeating-row transitions instead of fabricating seams, and enforces checked pixel/byte budgets.
    /// </summary>
    public static class ScrollStitchEngine
    {
        sealed class FrameData
        {
            public int Width;
            public int Height;
            public int Stride;
            public byte[] Pixels; // BGRA 32bpp
            public byte[] SampledLines; // compact contiguous BGR samples per axis line for L1/L2 cache speed
            public int SampledLineBytes;
        }

        sealed class AcceptedStrip
        {
            public FrameData Frame;
            public int SrcStart;
            public int Length;
        }

        public static bool TryStitch(
            IList<Bitmap> frames,
            ScrollAxis axis,
            ScrollBudget budget,
            out ScrollStitchResult result,
            out string code,
            out string error)
        {
            result = null;
            code = ErrorCodes.OK;
            error = null;
            if (budget == null) budget = new ScrollBudget();

            if (frames == null || frames.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "At least one frame is required for scroll stitching.";
                return false;
            }
            if (frames.Count > budget.MaxFrames)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Frame count (" + frames.Count + ") exceeds budget maxFrames (" + budget.MaxFrames + ").";
                return false;
            }

            if (frames[0] == null)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Frame[0] is null.";
                return false;
            }
            FrameData first = ExtractFrame(frames[0], axis);
            int frameW = first.Width;
            int frameH = first.Height;
            int axisSpan = axis == ScrollAxis.Vertical ? frameH : frameW;
            if (frameW < 8 || frameH < 8)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Frames must be at least 8x8 pixels.";
                return false;
            }

            List<FrameData> extracted = new List<FrameData>(frames.Count);
            extracted.Add(first);
            for (int i = 1; i < frames.Count; i++)
            {
                if (frames[i] == null)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Frame[" + i + "] is null.";
                    return false;
                }
                extracted.Add(ExtractFrame(frames[i], axis));
            }

            ScrollStitchResult res = new ScrollStitchResult();
            res.Axis = axis;
            res.AcceptedFrameCount = 1;

            ScrollFrameRecord baseRec = new ScrollFrameRecord();
            baseRec.FrameIndex = 0;
            baseRec.Decision = ScrollFrameDecision.BaseFrame;
            baseRec.Confidence = 1.0;
            baseRec.Reason = "Initial anchor frame.";
            res.FrameLog.Add(baseRec);

            // Detect global stationary leading/trailing bands across consecutive valid pairs (sticky header/footer/sidebar)
            int stickyLead = 0;
            int stickyTrail = 0;
            if (extracted.Count >= 2)
            {
                int minLead = axisSpan / 2;
                int minTrail = axisSpan / 2;
                int checkedPairs = 0;
                for (int i = 1; i < extracted.Count; i++)
                {
                    if (extracted[i].Width != frameW || extracted[i].Height != frameH) continue;
                    // Skip nearly identical frames when measuring stationary bands
                    double fullMae = ComputeRegionMae(extracted[i - 1], extracted[i], axis, 0, axisSpan, 0, budget.DuplicateMaeThreshold + 0.01);
                    if (fullMae <= budget.DuplicateMaeThreshold) continue;
                    int lead = DetectStationaryLead(extracted[i - 1], extracted[i], axis, axisSpan / 3);
                    int trail = DetectStationaryTrail(extracted[i - 1], extracted[i], axis, axisSpan / 3);
                    if (lead < minLead) minLead = lead;
                    if (trail < minTrail) minTrail = trail;
                    checkedPairs++;
                }
                if (checkedPairs > 0)
                {
                    stickyLead = minLead;
                    stickyTrail = minTrail;
                    if (stickyLead + stickyTrail > axisSpan - Math.Max(24, budget.MinOverlapPx + 8))
                    {
                        stickyLead = 0;
                        stickyTrail = 0;
                    }
                }
            }

            res.StickyLeadPx = stickyLead;
            res.StickyTrailPx = stickyTrail;

            int bodyStart = stickyLead;
            int bodyEnd = axisSpan - stickyTrail;
            int bodyLen = bodyEnd - bodyStart;

            List<AcceptedStrip> strips = new List<AcceptedStrip>();
            // Start with full lead + first frame's scrollable body
            AcceptedStrip initialStrip = new AcceptedStrip();
            initialStrip.Frame = first;
            initialStrip.SrcStart = 0;
            initialStrip.Length = bodyEnd;
            strips.Add(initialStrip);

            int currentBodyLength = bodyEnd;
            FrameData lastAccepted = first;
            double maeSum = 0.0;
            int seamCount = 0;

            for (int i = 1; i < extracted.Count; i++)
            {
                FrameData curr = extracted[i];
                ScrollFrameRecord rec = new ScrollFrameRecord();
                rec.FrameIndex = i;
                rec.StickyLeadPx = stickyLead;
                rec.StickyTrailPx = stickyTrail;

                if (curr.Width != frameW || curr.Height != frameH)
                {
                    rec.Decision = ScrollFrameDecision.RejectedDimensionMismatch;
                    rec.Reason = "Frame dimensions changed (" + curr.Width + "x" + curr.Height + " vs " + frameW + "x" + frameH + ").";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    res.Warnings.Add("Frame " + i + " rejected: dimension mismatch.");
                    continue;
                }

                // Check duplicate frame (zero scroll inside body) vs periodic repeating pattern!
                double zeroMae = ComputeRegionMae(lastAccepted, curr, axis, bodyStart, bodyLen, 0, budget.DuplicateMaeThreshold + 0.01);
                if (zeroMae <= budget.DuplicateMaeThreshold)
                {
                    int checkMax = bodyLen - Math.Max(budget.MinOverlapPx, 12);
                    double bestNonZero = double.MaxValue;
                    for (int d = 8; d <= checkMax; d += 2)
                    {
                        double nm = ComputeRegionMae(lastAccepted, curr, axis, bodyStart + d, bodyLen - d, -d, bestNonZero);
                        if (nm < bestNonZero) bestNonZero = nm;
                    }
                    if (bestNonZero - zeroMae < budget.AmbiguityMarginMae)
                    {
                        rec.Decision = ScrollFrameDecision.RejectedAmbiguousRepeating;
                        rec.ShiftPx = 0;
                        rec.BestMae = zeroMae;
                        rec.SecondBestMae = bestNonZero;
                        rec.Confidence = 0.0;
                        rec.Reason = "Ambiguous periodic repeating pattern detected (zero-shift and shifted overlaps indistinguishable); abstained.";
                        res.FrameLog.Add(rec);
                        res.RejectedFrameCount++;
                        res.Warnings.Add("Frame " + i + " abstained: periodic repeating pattern.");
                        continue;
                    }
                    rec.Decision = ScrollFrameDecision.DuplicateSkipped;
                    rec.ShiftPx = 0;
                    rec.BestMae = zeroMae;
                    rec.SecondBestMae = bestNonZero == double.MaxValue ? 255.0 : bestNonZero;
                    rec.Confidence = 1.0;
                    rec.Reason = "No scroll movement detected; duplicate frame skipped.";
                    res.FrameLog.Add(rec);
                    res.DuplicateFrameCount++;
                    continue;
                }

                // Search positive scroll shifts d in [MinShiftPx .. bodyLen - MinOverlapPx]
                int maxShift = bodyLen - Math.Max(budget.MinOverlapPx, 12);
                if (maxShift < budget.MinShiftPx)
                {
                    rec.Decision = ScrollFrameDecision.RejectedNoOverlap;
                    rec.Reason = "Scrollable region too narrow to estimate overlap.";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    continue;
                }

                int bestShift = -1;
                double bestMae = double.MaxValue;
                double[] shiftMaes = new double[maxShift + 1];
                for (int s = 0; s < shiftMaes.Length; s++) shiftMaes[s] = double.MaxValue;

                // Phase 1: Coarse stride-4 pass to immediately seed bestMae and a tight safe bound (|d - bestShift| >= 16)
                for (int d = budget.MinShiftPx; d <= maxShift; d += 4)
                {
                    double mae = ComputeRegionMae(lastAccepted, curr, axis, bodyStart + d, bodyLen - d, -d, double.MaxValue);
                    shiftMaes[d] = mae;
                    if (mae < bestMae)
                    {
                        bestMae = mae;
                        bestShift = d;
                    }
                }

                // Triangle-inequality bound: any shift with |d - bestShift| >= 16 guarantees >= 8 distance from any optimum
                double pruneBound = double.MaxValue;
                for (int d = budget.MinShiftPx; d <= maxShift; d += 4)
                {
                    if (Math.Abs(d - bestShift) >= 16 && shiftMaes[d] < pruneBound)
                        pruneBound = shiftMaes[d];
                }

                // Phase 2: Exact fine pass over remaining shifts using provably lossless early-abort bound
                for (int d = budget.MinShiftPx; d <= maxShift; d++)
                {
                    if ((d - budget.MinShiftPx) % 4 == 0) continue;
                    double mae = ComputeRegionMae(lastAccepted, curr, axis, bodyStart + d, bodyLen - d, -d, pruneBound);
                    shiftMaes[d] = mae;
                    if (mae < bestMae)
                    {
                        bestMae = mae;
                        bestShift = d;
                        // Recompute safe >= 16 bound if bestShift improved
                        double nb = double.MaxValue;
                        for (int k = budget.MinShiftPx; k <= maxShift; k++)
                        {
                            if (Math.Abs(k - bestShift) >= 16 && shiftMaes[k] < nb) nb = shiftMaes[k];
                        }
                        if (nb < pruneBound) pruneBound = nb;
                    }
                    else if (Math.Abs(d - bestShift) >= 16 && mae < pruneBound)
                    {
                        pruneBound = mae;
                    }
                }

                // Find best distinct alternative shift (at least 8 px away from bestShift) to detect repeating rows
                double secondBestMae = double.MaxValue;
                for (int d = budget.MinShiftPx; d <= maxShift; d++)
                {
                    if (Math.Abs(d - bestShift) < 8) continue;
                    if (shiftMaes[d] < secondBestMae) secondBestMae = shiftMaes[d];
                }
                if (secondBestMae == double.MaxValue) secondBestMae = 255.0;

                rec.ShiftPx = bestShift;
                rec.BestMae = bestMae;
                rec.SecondBestMae = secondBestMae;

                if (bestShift < 0 || bestMae > budget.MaxAcceptMae)
                {
                    rec.Decision = ScrollFrameDecision.RejectedNoOverlap;
                    rec.Confidence = 0.0;
                    rec.Reason = "No reliable overlap found (best MAE " + bestMae.ToString("0.00") + " > " + budget.MaxAcceptMae.ToString("0.0") + ").";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    res.Warnings.Add("Frame " + i + " abstained: no reliable overlap.");
                    continue;
                }

                double margin = secondBestMae - bestMae;
                if (margin < budget.AmbiguityMarginMae)
                {
                    rec.Decision = ScrollFrameDecision.RejectedAmbiguousRepeating;
                    rec.Confidence = Math.Max(0.0, Math.Min(1.0, margin / Math.Max(1.0, budget.AmbiguityMarginMae)));
                    rec.Reason = "Ambiguous repeating pattern detected (margin " + margin.ToString("0.00") + " < " + budget.AmbiguityMarginMae.ToString("0.0") + "); abstained to avoid broken seam.";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    res.Warnings.Add("Frame " + i + " abstained: ambiguous repeating pattern.");
                    continue;
                }

                int projectedTotal = currentBodyLength + bestShift + stickyTrail;
                int projW = axis == ScrollAxis.Vertical ? frameW : projectedTotal;
                int projH = axis == ScrollAxis.Vertical ? projectedTotal : frameH;
                long px, bytes;
                string budgetErr;
                if (projectedTotal > budget.MaxOutputLengthPx
                    || !GeometryMath.TryComputePixelBytes(projW, projH, 4, ResourceBudgets.MaxDecodedPixels, budget.MaxOutputBytes, out px, out bytes, out budgetErr))
                {
                    rec.Decision = ScrollFrameDecision.RejectedBudgetExceeded;
                    rec.Reason = "Scroll length/memory budget exceeded at frame " + i + ".";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    res.Warnings.Add("Stopped early: scroll output pixel/memory budget reached.");
                    break;
                }

                AcceptedStrip strip = new AcceptedStrip();
                strip.Frame = curr;
                strip.SrcStart = bodyEnd - bestShift;
                strip.Length = bestShift;
                strips.Add(strip);

                currentBodyLength += bestShift;
                lastAccepted = curr;
                maeSum += bestMae;
                seamCount++;

                rec.Decision = ScrollFrameDecision.Accepted;
                rec.Confidence = Math.Max(0.0, Math.Min(1.0, 1.0 - (bestMae / Math.Max(1.0, budget.MaxAcceptMae))));
                rec.Reason = "Merged with shift " + bestShift + " px (MAE " + bestMae.ToString("0.00") + ", margin " + margin.ToString("0.00") + ").";
                res.FrameLog.Add(rec);
                res.AcceptedFrameCount++;
            }

            // Append sticky trailing band once from the last accepted frame
            if (stickyTrail > 0)
            {
                AcceptedStrip trailStrip = new AcceptedStrip();
                trailStrip.Frame = lastAccepted;
                trailStrip.SrcStart = bodyEnd;
                trailStrip.Length = stickyTrail;
                strips.Add(trailStrip);
            }

            int finalTotal = currentBodyLength + stickyTrail;
            int outW = axis == ScrollAxis.Vertical ? frameW : finalTotal;
            int outH = axis == ScrollAxis.Vertical ? finalTotal : frameH;

            long finalPx, finalBytes;
            string finalErr;
            if (!GeometryMath.TryComputePixelBytes(outW, outH, 4, ResourceBudgets.MaxDecodedPixels, budget.MaxOutputBytes, out finalPx, out finalBytes, out finalErr))
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = finalErr;
                return false;
            }

            res.StitchedImage = AssembleBitmap(strips, axis, outW, outH);
            res.OutputWidthPx = outW;
            res.OutputHeightPx = outH;
            res.MeanSeamMae = seamCount > 0 ? maeSum / seamCount : 0.0;

            if (extracted.Count > 1 && res.AcceptedFrameCount == 1 && res.RejectedFrameCount > 0)
            {
                res.Abstained = true;
                res.IsPartial = true;
                res.Status = "abstained";
            }
            else if (res.RejectedFrameCount > 0)
            {
                res.IsPartial = true;
                res.Status = "partial";
            }
            else
            {
                res.Status = "completed";
            }

            result = res;
            return true;
        }

        /// <summary>
        /// Bidirectional scroll stitching (P3-01): supports extending in both forward (+delta) and reverse
        /// (-delta) directions along the chosen axis while skipping revisited overlap regions without duplicating rows/columns.
        /// </summary>
        public static bool TryStitchBidirectional(
            IList<Bitmap> frames,
            ScrollAxis axis,
            ScrollBudget budget,
            out ScrollStitchResult result,
            out string code,
            out string error)
        {
            result = null;
            code = ErrorCodes.OK;
            error = null;
            if (budget == null) budget = new ScrollBudget();

            if (frames == null || frames.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "At least one frame is required for bidirectional scroll stitching.";
                return false;
            }
            if (frames.Count > budget.MaxFrames)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Frame count (" + frames.Count + ") exceeds budget (" + budget.MaxFrames + ").";
                return false;
            }

            List<FrameData> extracted = new List<FrameData>();
            for (int i = 0; i < frames.Count; i++)
            {
                if (frames[i] == null)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Frame[" + i + "] is null.";
                    return false;
                }
                extracted.Add(ExtractFrame(frames[i], axis));
            }

            FrameData first = extracted[0];
            int frameW = first.Width;
            int frameH = first.Height;
            int axisSpan = axis == ScrollAxis.Vertical ? frameH : frameW;
            int crossSpan = axis == ScrollAxis.Vertical ? frameW : frameH;

            ScrollStitchResult res = new ScrollStitchResult();
            res.Axis = axis;
            res.AcceptedFrameCount = 1;
            ScrollFrameRecord baseRec = new ScrollFrameRecord();
            baseRec.FrameIndex = 0;
            baseRec.Decision = ScrollFrameDecision.BaseFrame;
            baseRec.Confidence = 1.0;
            baseRec.Reason = "Bidirectional anchor frame at offset 0.";
            res.FrameLog.Add(baseRec);

            // Detect sticky bands
            int stickyLead = 0, stickyTrail = 0;
            if (extracted.Count >= 2)
            {
                int minLead = axisSpan / 2, minTrail = axisSpan / 2, checkedPairs = 0;
                for (int i = 1; i < extracted.Count; i++)
                {
                    if (extracted[i].Width != frameW || extracted[i].Height != frameH) continue;
                    if (ComputeRegionMae(extracted[i - 1], extracted[i], axis, 0, axisSpan, 0, budget.DuplicateMaeThreshold + 0.01) <= budget.DuplicateMaeThreshold) continue;
                    int lead = DetectStationaryLead(extracted[i - 1], extracted[i], axis, axisSpan / 3);
                    int trail = DetectStationaryTrail(extracted[i - 1], extracted[i], axis, axisSpan / 3);
                    if (lead < minLead) minLead = lead;
                    if (trail < minTrail) minTrail = trail;
                    checkedPairs++;
                }
                if (checkedPairs > 0)
                {
                    stickyLead = minLead;
                    stickyTrail = minTrail;
                    if (stickyLead + stickyTrail > axisSpan - Math.Max(24, budget.MinOverlapPx + 8))
                    {
                        stickyLead = 0; stickyTrail = 0;
                    }
                }
            }
            res.StickyLeadPx = stickyLead;
            res.StickyTrailPx = stickyTrail;

            int bodyStart = stickyLead;
            int bodyEnd = axisSpan - stickyTrail;
            int bodyLen = bodyEnd - bodyStart;

            // Strips strictly covering scrollable body [minPos, maxPos) in canvas space
            List<AcceptedStrip> bodyStrips = new List<AcceptedStrip>();
            AcceptedStrip baseBody = new AcceptedStrip();
            baseBody.Frame = first;
            baseBody.SrcStart = bodyStart;
            baseBody.Length = bodyLen;
            bodyStrips.Add(baseBody);

            int minPos = 0;
            int maxPos = bodyLen;
            int cursorPos = 0;
            FrameData lastAccepted = first;
            double maeSum = 0.0;
            int seamCount = 0;

            for (int i = 1; i < extracted.Count; i++)
            {
                FrameData curr = extracted[i];
                ScrollFrameRecord rec = new ScrollFrameRecord();
                rec.FrameIndex = i;
                rec.StickyLeadPx = stickyLead;
                rec.StickyTrailPx = stickyTrail;

                if (curr.Width != frameW || curr.Height != frameH)
                {
                    rec.Decision = ScrollFrameDecision.RejectedDimensionMismatch;
                    rec.Reason = "Frame dimensions changed.";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    continue;
                }

                double zeroMae = ComputeRegionMae(lastAccepted, curr, axis, bodyStart, bodyLen, 0, budget.DuplicateMaeThreshold + 0.01);
                if (zeroMae <= budget.DuplicateMaeThreshold)
                {
                    int checkMax = bodyLen - Math.Max(budget.MinOverlapPx, 12);
                    double bestNonZero = double.MaxValue;
                    for (int d = 8; d <= checkMax; d += 2)
                    {
                        double nm = ComputeRegionMae(lastAccepted, curr, axis, bodyStart + d, bodyLen - d, -d, bestNonZero);
                        if (nm < bestNonZero) bestNonZero = nm;
                    }
                    if (bestNonZero - zeroMae < budget.AmbiguityMarginMae)
                    {
                        rec.Decision = ScrollFrameDecision.RejectedAmbiguousRepeating;
                        rec.BestMae = zeroMae;
                        rec.SecondBestMae = bestNonZero;
                        rec.Reason = "Ambiguous periodic repeating pattern detected; abstained.";
                        res.FrameLog.Add(rec);
                        res.RejectedFrameCount++;
                        continue;
                    }
                    rec.Decision = ScrollFrameDecision.DuplicateSkipped;
                    rec.BestMae = zeroMae;
                    rec.Confidence = 1.0;
                    rec.Reason = "No scroll movement; duplicate skipped.";
                    res.FrameLog.Add(rec);
                    res.DuplicateFrameCount++;
                    continue;
                }

                int maxShift = bodyLen - Math.Max(budget.MinOverlapPx, 12);
                int bestSignedShift = 0;
                double bestMae = double.MaxValue;
                int span = maxShift >= budget.MinShiftPx ? maxShift : 0;
                double[] fwdMaes = span > 0 ? new double[span + 1] : null;
                double[] revMaes = span > 0 ? new double[span + 1] : null;
                if (span > 0)
                {
                    for (int s = 0; s <= span; s++) { fwdMaes[s] = double.MaxValue; revMaes[s] = double.MaxValue; }

                    // Phase 1: Coarse stride-4 pass across forward (+d) and backward (-d) shifts
                    for (int d = budget.MinShiftPx; d <= maxShift; d += 4)
                    {
                        int ov = bodyLen - d;
                        double fwd = ComputeRegionMae(lastAccepted, curr, axis, bodyStart + d, ov, -d, double.MaxValue);
                        fwdMaes[d] = fwd;
                        if (fwd < bestMae) { bestMae = fwd; bestSignedShift = d; }

                        double rev = ComputeRegionMae(lastAccepted, curr, axis, bodyStart, ov, d, double.MaxValue);
                        revMaes[d] = rev;
                        if (rev < bestMae) { bestMae = rev; bestSignedShift = -d; }
                    }

                    // Triangle-inequality bound: any shift with |s - bestSignedShift| >= 12 guarantees >= 6 distance from any optimum
                    double pruneBound = double.MaxValue;
                    for (int d = budget.MinShiftPx; d <= maxShift; d += 4)
                    {
                        if (Math.Abs(d - bestSignedShift) >= 12 && fwdMaes[d] < pruneBound) pruneBound = fwdMaes[d];
                        if (Math.Abs(-d - bestSignedShift) >= 12 && revMaes[d] < pruneBound) pruneBound = revMaes[d];
                    }

                    // Phase 2: Exact fine pass over remaining shifts with provably lossless early abort
                    for (int d = budget.MinShiftPx; d <= maxShift; d++)
                    {
                        if ((d - budget.MinShiftPx) % 4 == 0) continue;
                        int ov = bodyLen - d;

                        double fwd = ComputeRegionMae(lastAccepted, curr, axis, bodyStart + d, ov, -d, pruneBound);
                        fwdMaes[d] = fwd;
                        bool improved = false;
                        if (fwd < bestMae) { bestMae = fwd; bestSignedShift = d; improved = true; }
                        else if (Math.Abs(d - bestSignedShift) >= 12 && fwd < pruneBound) pruneBound = fwd;

                        double rev = ComputeRegionMae(lastAccepted, curr, axis, bodyStart, ov, d, pruneBound);
                        revMaes[d] = rev;
                        if (rev < bestMae) { bestMae = rev; bestSignedShift = -d; improved = true; }
                        else if (Math.Abs(-d - bestSignedShift) >= 12 && rev < pruneBound) pruneBound = rev;

                        if (improved)
                        {
                            double nb = double.MaxValue;
                            for (int k = budget.MinShiftPx; k <= maxShift; k++)
                            {
                                if (Math.Abs(k - bestSignedShift) >= 12 && fwdMaes[k] < nb) nb = fwdMaes[k];
                                if (Math.Abs(-k - bestSignedShift) >= 12 && revMaes[k] < nb) nb = revMaes[k];
                            }
                            if (nb < pruneBound) pruneBound = nb;
                        }
                    }
                }

                double secondBest = double.MaxValue;
                if (span > 0)
                {
                    for (int d = budget.MinShiftPx; d <= maxShift; d++)
                    {
                        if (Math.Abs(d - bestSignedShift) >= 6 && fwdMaes[d] < secondBest) secondBest = fwdMaes[d];
                        if (Math.Abs(-d - bestSignedShift) >= 6 && revMaes[d] < secondBest) secondBest = revMaes[d];
                    }
                }

                rec.ShiftPx = bestSignedShift;
                rec.BestMae = bestMae;
                rec.SecondBestMae = secondBest == double.MaxValue ? 255.0 : secondBest;

                if (bestSignedShift == 0 || bestMae > budget.MaxAcceptMae)
                {
                    rec.Decision = ScrollFrameDecision.RejectedNoOverlap;
                    rec.Reason = "No reliable bidirectional overlap (best MAE " + bestMae.ToString("0.00") + ").";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    continue;
                }
                if (secondBest - bestMae < budget.AmbiguityMarginMae)
                {
                    rec.Decision = ScrollFrameDecision.RejectedAmbiguousRepeating;
                    rec.Reason = "Ambiguous repeating overlap in bidirectional search.";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    continue;
                }

                int nextCursor = cursorPos + bestSignedShift;
                int nextEnd = nextCursor + bodyLen;
                int extraForward = Math.Max(0, nextEnd - maxPos);
                int extraBackward = Math.Max(0, minPos - nextCursor);

                int projectedLen = (maxPos - minPos) + extraForward + extraBackward + stickyLead + stickyTrail;
                long projPx, projBytes;
                string projErr;
                if (projectedLen > budget.MaxOutputLengthPx ||
                    !GeometryMath.TryComputePixelBytes(
                        axis == ScrollAxis.Vertical ? crossSpan : projectedLen,
                        axis == ScrollAxis.Vertical ? projectedLen : crossSpan,
                        4, ResourceBudgets.MaxDecodedPixels, budget.MaxOutputBytes, out projPx, out projBytes, out projErr))
                {
                    rec.Decision = ScrollFrameDecision.RejectedBudgetExceeded;
                    rec.Reason = "Bidirectional output budget reached.";
                    res.FrameLog.Add(rec);
                    res.RejectedFrameCount++;
                    break;
                }

                cursorPos = nextCursor;
                lastAccepted = curr;
                maeSum += bestMae;
                seamCount++;

                if (extraForward > 0)
                {
                    AcceptedStrip s = new AcceptedStrip();
                    s.Frame = curr;
                    s.SrcStart = bodyEnd - extraForward;
                    s.Length = extraForward;
                    bodyStrips.Add(s);
                    maxPos += extraForward;
                    rec.Decision = ScrollFrameDecision.Accepted;
                    rec.Confidence = Math.Max(0.0, Math.Min(1.0, 1.0 - (bestMae / Math.Max(1.0, budget.MaxAcceptMae))));
                    rec.Reason = "Extended forward by " + extraForward + " px (shift +" + bestSignedShift + " px).";
                    res.FrameLog.Add(rec);
                    res.AcceptedFrameCount++;
                }
                else if (extraBackward > 0)
                {
                    AcceptedStrip s = new AcceptedStrip();
                    s.Frame = curr;
                    s.SrcStart = bodyStart;
                    s.Length = extraBackward;
                    bodyStrips.Insert(0, s);
                    minPos -= extraBackward;
                    rec.Decision = ScrollFrameDecision.Accepted;
                    rec.Confidence = Math.Max(0.0, Math.Min(1.0, 1.0 - (bestMae / Math.Max(1.0, budget.MaxAcceptMae))));
                    rec.Reason = "Extended backward by " + extraBackward + " px (shift " + bestSignedShift + " px).";
                    res.FrameLog.Add(rec);
                    res.AcceptedFrameCount++;
                }
                else
                {
                    rec.Decision = ScrollFrameDecision.RevisitedOverlapSkipped;
                    rec.Confidence = Math.Max(0.0, Math.Min(1.0, 1.0 - (bestMae / Math.Max(1.0, budget.MaxAcceptMae))));
                    rec.Reason = "Frame scrolled within already-captured span [" + minPos + ".." + maxPos + "] (shift " + bestSignedShift + " px); zero duplication.";
                    res.FrameLog.Add(rec);
                    res.DuplicateFrameCount++;
                }
            }

            List<AcceptedStrip> finalStrips = new List<AcceptedStrip>();
            if (stickyLead > 0)
            {
                AcceptedStrip leadS = new AcceptedStrip();
                leadS.Frame = first;
                leadS.SrcStart = 0;
                leadS.Length = stickyLead;
                finalStrips.Add(leadS);
            }
            for (int i = 0; i < bodyStrips.Count; i++) finalStrips.Add(bodyStrips[i]);
            if (stickyTrail > 0)
            {
                AcceptedStrip trailS = new AcceptedStrip();
                trailS.Frame = lastAccepted;
                trailS.SrcStart = bodyEnd;
                trailS.Length = stickyTrail;
                finalStrips.Add(trailS);
            }

            int totalLen = (maxPos - minPos) + stickyLead + stickyTrail;
            int outW = axis == ScrollAxis.Vertical ? frameW : totalLen;
            int outH = axis == ScrollAxis.Vertical ? totalLen : frameH;

            res.StitchedImage = AssembleBitmap(finalStrips, axis, outW, outH);
            res.OutputWidthPx = outW;
            res.OutputHeightPx = outH;
            res.MeanSeamMae = seamCount > 0 ? maeSum / seamCount : 0.0;
            if (extracted.Count > 1 && res.AcceptedFrameCount == 1 && res.RejectedFrameCount > 0)
            {
                res.Abstained = true;
                res.IsPartial = true;
                res.Status = "abstained";
            }
            else if (res.RejectedFrameCount > 0)
            {
                res.IsPartial = true;
                res.Status = "partial";
            }
            else
            {
                res.Status = "completed";
            }
            result = res;
            return true;
        }

        static FrameData ExtractFrame(Bitmap bmp, ScrollAxis axis)
        {
            Bitmap argb = bmp.PixelFormat == PixelFormat.Format32bppArgb
                ? bmp
                : bmp.Clone(new Rectangle(0, 0, bmp.Width, bmp.Height), PixelFormat.Format32bppArgb);
            try
            {
                FrameData fd = new FrameData();
                fd.Width = argb.Width;
                fd.Height = argb.Height;
                BitmapData bd = argb.LockBits(new Rectangle(0, 0, argb.Width, argb.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int rawStride = bd.Stride;
                    fd.Stride = Math.Abs(rawStride);
                    fd.Pixels = new byte[fd.Stride * fd.Height];
                    if (rawStride > 0)
                    {
                        Marshal.Copy(bd.Scan0, fd.Pixels, 0, fd.Pixels.Length);
                    }
                    else
                    {
                        for (int y = 0; y < fd.Height; y++)
                        {
                            IntPtr rowPtr = new IntPtr(bd.Scan0.ToInt64() + (long)y * rawStride);
                            Marshal.Copy(rowPtr, fd.Pixels, y * fd.Stride, fd.Stride);
                        }
                    }
                }
                finally
                {
                    argb.UnlockBits(bd);
                }

                // Pre-extract compact contiguous BGR samples per axis line for L1/L2 cache speed
                byte[] pix = fd.Pixels;
                int stride = fd.Stride;
                if (axis == ScrollAxis.Vertical)
                {
                    int step = Math.Max(1, fd.Width / 96);
                    int count = (fd.Width + step - 1) / step;
                    int lineBytes = count * 3;
                    byte[] sampled = new byte[fd.Height * lineBytes];
                    for (int y = 0; y < fd.Height; y++)
                    {
                        int srcRow = y * stride;
                        int dst = y * lineBytes;
                        for (int x = 0; x < fd.Width; x += step)
                        {
                            int si = srcRow + x * 4;
                            sampled[dst] = pix[si];
                            sampled[dst + 1] = pix[si + 1];
                            sampled[dst + 2] = pix[si + 2];
                            dst += 3;
                        }
                    }
                    fd.SampledLines = sampled;
                    fd.SampledLineBytes = lineBytes;
                }
                else
                {
                    int step = Math.Max(1, fd.Height / 96);
                    int count = (fd.Height + step - 1) / step;
                    int lineBytes = count * 3;
                    byte[] sampled = new byte[fd.Width * lineBytes];
                    for (int x = 0; x < fd.Width; x++)
                    {
                        int ix = x * 4;
                        int dst = x * lineBytes;
                        for (int y = 0; y < fd.Height; y += step)
                        {
                            int si = y * stride + ix;
                            sampled[dst] = pix[si];
                            sampled[dst + 1] = pix[si + 1];
                            sampled[dst + 2] = pix[si + 2];
                            dst += 3;
                        }
                    }
                    fd.SampledLines = sampled;
                    fd.SampledLineBytes = lineBytes;
                }
                return fd;
            }
            finally
            {
                if (!object.ReferenceEquals(argb, bmp)) argb.Dispose();
            }
        }

        static int DetectStationaryLead(FrameData prev, FrameData curr, ScrollAxis axis, int maxBand)
        {
            int count = 0;
            for (int pos = 0; pos < maxBand; pos++)
            {
                if (LineMae(prev, pos, curr, pos, axis) <= 1.2) count++;
                else break;
            }
            return count >= 6 ? count : 0;
        }

        static int DetectStationaryTrail(FrameData prev, FrameData curr, ScrollAxis axis, int maxBand)
        {
            int span = axis == ScrollAxis.Vertical ? prev.Height : prev.Width;
            int count = 0;
            for (int offset = 0; offset < maxBand; offset++)
            {
                int pos = span - 1 - offset;
                if (LineMae(prev, pos, curr, pos, axis) <= 1.2) count++;
                else break;
            }
            return count >= 6 ? count : 0;
        }

        static double LineMae(FrameData a, int posA, FrameData b, int posB, ScrollAxis axis)
        {
            int lineBytes = a.SampledLineBytes;
            if (lineBytes <= 0 || b.SampledLineBytes != lineBytes) return 255.0;
            byte[] sa = a.SampledLines;
            byte[] sb = b.SampledLines;
            int offA = posA * lineBytes;
            int offB = posB * lineBytes;
            int diff = 0;
            for (int i = 0; i < lineBytes; i++)
            {
                int d = sa[offA + i] - sb[offB + i];
                diff += d < 0 ? -d : d;
            }
            return (double)diff / lineBytes;
        }

        static double ComputeRegionMae(FrameData prev, FrameData curr, ScrollAxis axis, int prevStart, int overlapLen, int currDelta, double abortAboveMae)
        {
            if (overlapLen <= 0) return 255.0;
            int lineBytes = prev.SampledLineBytes;
            if (lineBytes <= 0 || curr.SampledLineBytes != lineBytes) return 255.0;
            int lineStep = Math.Max(1, overlapLen / 32);
            int totalLines = (overlapLen + lineStep - 1) / lineStep;
            if (totalLines <= 0) return 255.0;

            long totalDenom = (long)totalLines * lineBytes;
            long maxDiff = (abortAboveMae >= 255.0 || double.IsInfinity(abortAboveMae))
                ? long.MaxValue
                : (long)Math.Ceiling(abortAboveMae * totalDenom) + 1L;

            byte[] sa = prev.SampledLines;
            byte[] sb = curr.SampledLines;
            long totalDiff = 0;
            for (int k = 0; k < overlapLen; k += lineStep)
            {
                int pPos = prevStart + k;
                int cPos = pPos + currDelta;
                int offA = pPos * lineBytes;
                int offB = cPos * lineBytes;
                int lineDiff = 0;
                for (int i = 0; i < lineBytes; i++)
                {
                    int d = sa[offA + i] - sb[offB + i];
                    lineDiff += d < 0 ? -d : d;
                }
                totalDiff += lineDiff;
                if (totalDiff > maxDiff) return (double)totalDiff / totalDenom;
            }
            return (double)totalDiff / totalDenom;
        }

        static Bitmap AssembleBitmap(List<AcceptedStrip> strips, ScrollAxis axis, int outW, int outH)
        {
            Bitmap dst = new Bitmap(outW, outH, PixelFormat.Format32bppArgb);
            BitmapData bd = dst.LockBits(new Rectangle(0, 0, outW, outH), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int rawStride = bd.Stride;
                int dstStride = Math.Abs(rawStride);
                if (axis == ScrollAxis.Vertical && rawStride > 0)
                {
                    // Direct strip-wise Marshal.Copy directly into locked DIB (zero temporary full-canvas buffer)
                    int cursor = 0;
                    long basePtr = bd.Scan0.ToInt64();
                    int rowBytes = outW * 4;
                    for (int s = 0; s < strips.Count; s++)
                    {
                        AcceptedStrip st = strips[s];
                        if (st.Frame.Stride == dstStride && dstStride == rowBytes)
                        {
                            Marshal.Copy(
                                st.Frame.Pixels,
                                st.SrcStart * dstStride,
                                new IntPtr(basePtr + (long)cursor * dstStride),
                                st.Length * dstStride);
                        }
                        else
                        {
                            for (int row = 0; row < st.Length; row++)
                            {
                                Marshal.Copy(
                                    st.Frame.Pixels,
                                    (st.SrcStart + row) * st.Frame.Stride,
                                    new IntPtr(basePtr + (long)(cursor + row) * dstStride),
                                    rowBytes);
                            }
                        }
                        cursor += st.Length;
                    }
                }
                else
                {
                    byte[] outBytes = new byte[dstStride * outH];
                    int cursor = 0;
                    for (int s = 0; s < strips.Count; s++)
                    {
                        AcceptedStrip st = strips[s];
                        if (axis == ScrollAxis.Vertical)
                        {
                            for (int row = 0; row < st.Length; row++)
                            {
                                int srcOff = (st.SrcStart + row) * st.Frame.Stride;
                                int dstOff = (cursor + row) * dstStride;
                                Buffer.BlockCopy(st.Frame.Pixels, srcOff, outBytes, dstOff, outW * 4);
                            }
                        }
                        else
                        {
                            for (int y = 0; y < outH; y++)
                            {
                                int srcOff = y * st.Frame.Stride + st.SrcStart * 4;
                                int dstOff = y * dstStride + cursor * 4;
                                Buffer.BlockCopy(st.Frame.Pixels, srcOff, outBytes, dstOff, st.Length * 4);
                            }
                        }
                        cursor += st.Length;
                    }
                    if (rawStride > 0)
                    {
                        Marshal.Copy(outBytes, 0, bd.Scan0, outBytes.Length);
                    }
                    else
                    {
                        for (int y = 0; y < outH; y++)
                        {
                            Marshal.Copy(outBytes, y * dstStride, new IntPtr(bd.Scan0.ToInt64() + (long)y * rawStride), dstStride);
                        }
                    }
                }
            }
            finally
            {
                dst.UnlockBits(bd);
            }
            return dst;
        }
    }

    public enum AutoScrollStopReason
    {
        None = 0,
        UserStopped = 1,
        EndOfContentReached = 2,
        MaxStepsReached = 3,
        MaxDurationReached = 4,
        FocusOrTargetChanged = 5,
        TopologyChanged = 6,
        StitchPausedForRealign = 7
    }

    /// <summary>
    /// Bounded, user-started automatic scroll controller (CAP-10, R-35).
    /// Strictly a capture-specific state machine scoped to one visible selected region;
    /// pauses/stops immediately on focus, target window, or monitor topology change.
    /// Never exposes generic keyboard/click/navigation automation.
    /// </summary>
    public sealed class AutoScrollController
    {
        public int MaxSteps = 30;
        public int MaxDurationSeconds = 20;
        public int MaxConsecutiveDuplicates = 3;
        public int MaxConsecutiveRejections = 2;

        public bool IsRunning { get; private set; }
        public bool UserInitiated { get; private set; }
        public int StepsTaken { get; private set; }
        public int ConsecutiveDuplicates { get; private set; }
        public int ConsecutiveRejections { get; private set; }
        public AutoScrollStopReason StopReason { get; private set; }
        public string StopMessage { get; private set; }

        DateTime startedUtc;
        IntPtr targetHwnd;
        IntRect[] initialTopology;

        public bool StartByUser(IntPtr targetWindowHandle, IntRect[] monitorTopology, out string error)
        {
            error = null;
            if (targetWindowHandle == IntPtr.Zero)
            {
                error = "Auto-scroll requires a visible target window handle.";
                return false;
            }
            UserInitiated = true;
            IsRunning = true;
            StepsTaken = 0;
            ConsecutiveDuplicates = 0;
            ConsecutiveRejections = 0;
            StopReason = AutoScrollStopReason.None;
            StopMessage = "";
            startedUtc = DateTime.UtcNow;
            targetHwnd = targetWindowHandle;
            initialTopology = monitorTopology ?? new IntRect[0];
            return true;
        }

        public bool CanPerformNextStep(IntPtr currentForegroundHwnd, IntRect[] currentTopology, DateTime utcNow, out string reason)
        {
            reason = null;
            if (!IsRunning || !UserInitiated)
            {
                reason = "Auto-scroll is not running.";
                return false;
            }
            if (currentForegroundHwnd != targetHwnd)
            {
                Stop(AutoScrollStopReason.FocusOrTargetChanged, "Paused: target window focus changed.");
                reason = StopMessage;
                return false;
            }
            if (initialTopology.Length > 0 && currentTopology != null)
            {
                if (initialTopology.Length != currentTopology.Length)
                {
                    Stop(AutoScrollStopReason.TopologyChanged, "Stopped: monitor topology changed.");
                    reason = StopMessage;
                    return false;
                }
                for (int i = 0; i < initialTopology.Length; i++)
                {
                    if (!initialTopology[i].Equals(currentTopology[i]))
                    {
                        Stop(AutoScrollStopReason.TopologyChanged, "Stopped: monitor bounds changed.");
                        reason = StopMessage;
                        return false;
                    }
                }
            }
            if (StepsTaken >= MaxSteps)
            {
                Stop(AutoScrollStopReason.MaxStepsReached, "Stopped: reached bounded max auto-scroll steps (" + MaxSteps + ").");
                reason = StopMessage;
                return false;
            }
            if ((utcNow - startedUtc).TotalSeconds >= MaxDurationSeconds)
            {
                Stop(AutoScrollStopReason.MaxDurationReached, "Stopped: reached bounded auto-scroll duration (" + MaxDurationSeconds + " s).");
                reason = StopMessage;
                return false;
            }
            return true;
        }

        public void RecordStepOutcome(ScrollFrameDecision decision)
        {
            if (!IsRunning) return;
            StepsTaken++;
            if (decision == ScrollFrameDecision.DuplicateSkipped)
            {
                ConsecutiveDuplicates++;
                ConsecutiveRejections = 0;
                if (ConsecutiveDuplicates >= MaxConsecutiveDuplicates)
                    Stop(AutoScrollStopReason.EndOfContentReached, "End of scrollable content reached.");
            }
            else if (decision == ScrollFrameDecision.RejectedNoOverlap || decision == ScrollFrameDecision.RejectedAmbiguousRepeating)
            {
                ConsecutiveRejections++;
                ConsecutiveDuplicates = 0;
                if (ConsecutiveRejections >= MaxConsecutiveRejections)
                    Stop(AutoScrollStopReason.StitchPausedForRealign, "Paused: scroll alignment uncertain; please scroll manually.");
            }
            else if (decision == ScrollFrameDecision.RejectedBudgetExceeded)
            {
                Stop(AutoScrollStopReason.MaxStepsReached, "Stopped: output size budget reached.");
            }
            else
            {
                ConsecutiveDuplicates = 0;
                ConsecutiveRejections = 0;
            }
        }

        public void Stop(AutoScrollStopReason reason, string message)
        {
            IsRunning = false;
            StopReason = reason;
            StopMessage = message ?? reason.ToString();
        }
    }
}
