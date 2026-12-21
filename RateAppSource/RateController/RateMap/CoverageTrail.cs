using GMap.NET;
using GMap.NET.WindowsForms;
using RateController.Classes;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RateController.RateMap
{
    /// <summary>A strip of the trail across the boom (Section_Mapping_Edit_List.md S7): its left and right edge from the
    /// centre line, m, + = left.</summary>
    public struct TrailSpan
    {
        public double LeftM;
        public double RightM;

        public TrailSpan(double leftM, double rightM)
        {
            LeftM = leftM;
            RightM = rightM;
        }

        public double Width { get { return LeftM - RightM; } }

        // the whole width, centred
        public static List<TrailSpan> Full(double widthMeters)
        {
            double Half = Math.Max(widthMeters, 0.01) / 2.0;
            return new List<TrailSpan> { new TrailSpan(Half, -Half) };
        }

        /// <summary>S8: one span per run of neighbouring sections on, the sections laid out left to right (section 1 on
        /// the left) and centred on the row's position. null (no mask, or widths that don't fit it) = the whole width.</summary>
        public static List<TrailSpan> FromMask(bool[] Mask, int[] Widths_cm, double FullWidthMeters)
        {
            List<TrailSpan> Result = null;
            if (Mask != null && Widths_cm != null && Mask.Length == Widths_cm.Length && Mask.Length > 0)
            {
                double Total = Widths_cm.Sum() / 100.0;
                if (Total > 0.01)
                {
                    Result = new List<TrailSpan>();
                    double Left = Total / 2.0;      // the next section's left edge
                    int s = 0;
                    while (s < Mask.Length)
                    {
                        double SecW = Widths_cm[s] / 100.0;
                        if (Mask[s])
                        {
                            double RunLeft = Left;
                            while (s < Mask.Length && Mask[s])
                            {
                                Left -= Widths_cm[s] / 100.0;
                                s++;
                            }
                            Result.Add(new TrailSpan(RunLeft, Left));
                        }
                        else
                        {
                            Left -= SecW;
                            s++;
                        }
                    }
                }
            }
            if (Result == null) Result = Full(FullWidthMeters);
            return Result;
        }
    }

    public class CoverageTrail
    {
        private const double NearZero = 0.01;
        private const double SameEdgeM = 0.01;
        private readonly object _lock = new object();
        private readonly List<Segment> _segments = new List<Segment>();
        private readonly Dictionary<int, OpenGroup> _openGroups = new Dictionary<int, OpenGroup>();    // per run: its last band group drawn (band held across incremental draws, polygon extended live)
        private List<SpanRun> _prevSpans = new List<SpanRun>();                            // the spans the last segments were drawn with, and their runs
        private bool _hasPrev;
        private int _lastDrawnSegmentIndex = 0;
        private PointLatLng _prev;
        private int _runId;

        // maxGapMeters: a jump further than this starts a new run. The live trail passes its own (wider) snap distance,
        // as the last saved row can lag the shown product's point by the offsets and tool distance
        public void AddPoint(PointLatLng pos, double headingDeg, double rate, double implementWidthMeters, double maxGapMeters = 5.0)
        {
            AddPoint(pos, headingDeg, rate, TrailSpan.Full(implementWidthMeters), maxGapMeters);
        }

        /// <summary>S7: one segment per span (run of neighbouring sections on). A span that keeps its edges continues its
        /// chain; a span that starts, ends or moves starts a new one, so a pass with no change stays one polygon per band.</summary>
        public void AddPoint(PointLatLng pos, double headingDeg, double rate, List<TrailSpan> spans, double maxGapMeters = 5.0)
        {
            lock (_lock)
            {
                if (rate <= NearZero || spans == null || spans.Count == 0)
                {
                    _hasPrev = false;
                    _prevSpans.Clear();
                    _prev = pos;
                    return;
                }

                if (!_hasPrev)
                {
                    _prev = pos;
                    _hasPrev = true;
                    _prevSpans.Clear();
                    return;
                }

                double implementWidthMeters = Math.Max(spans.Max(S => S.LeftM) - spans.Min(S => S.RightM), 0.01);

                var prev = _prev;
                var curr = pos;

                const double metersPerDegLat = 111320.0;
                double latRad = prev.Lat * Math.PI / 180.0;
                double metersPerDegLng = metersPerDegLat * Math.Cos(latRad);

                double dxMeters = (curr.Lng - prev.Lng) * metersPerDegLng;
                double dyMeters = (curr.Lat - prev.Lat) * metersPerDegLat;
                double distMeters = Math.Sqrt(dxMeters * dxMeters + dyMeters * dyMeters);

                // Large-gap break: if we jumped too far, start a new run and don't bridge.
                if (distMeters > maxGapMeters)
                {
                    _hasPrev = false;
                    _prevSpans.Clear();
                    _prev = curr;
                    _runId++;
                    return;
                }

                // Very small movement: synthesize a minimal segment along heading
                if (distMeters < 0.01)
                {
                    double synth = Math.Max(implementWidthMeters * 0.02, 0.02);
                    double theta = headingDeg * Math.PI / 180.0;
                    double east = Math.Sin(theta);
                    double north = Math.Cos(theta);
                    double dLng = (synth * east) / metersPerDegLng;
                    double dLat = (synth * north) / metersPerDegLat;
                    curr = new PointLatLng(prev.Lat + dLat, prev.Lng + dLng);
                }

                List<SpanRun> NowSpans = new List<SpanRun>();
                foreach (TrailSpan Sp in spans)
                {
                    // the same edges as a span of the last point: its chain goes on, else a new chain
                    int Run = -1;
                    foreach (SpanRun Old in _prevSpans)
                    {
                        if (Math.Abs(Old.Span.LeftM - Sp.LeftM) < SameEdgeM && Math.Abs(Old.Span.RightM - Sp.RightM) < SameEdgeM)
                        {
                            Run = Old.RunId;
                            break;
                        }
                    }
                    if (Run < 0) Run = ++_runId;
                    NowSpans.Add(new SpanRun { Span = Sp, RunId = Run });

                    PointLatLng prevLeft;
                    PointLatLng prevRight;
                    PointLatLng currLeft;
                    PointLatLng currRight;
                    ComputeCorners(prev, curr, Sp.LeftM, Sp.RightM, out prevLeft, out prevRight, out currLeft, out currRight);

                    _segments.Add(new Segment
                    {
                        Prev = prev,
                        Curr = curr,
                        Rate = rate,
                        LeftM = Sp.LeftM,
                        RightM = Sp.RightM,
                        PrevLeft = prevLeft,
                        PrevRight = prevRight,
                        CurrLeft = currLeft,
                        CurrRight = currRight,
                        RunId = Run
                    });
                }
                _prevSpans = NowSpans;

                _prev = pos;
            }
        }

        public void Break()
        {
            lock (_lock)
            {
                _hasPrev = false;
                _prevSpans.Clear();
                _runId++;
            }
        }

        public void DrawTrail(GMapOverlay overlay, out List<double> PolyRates, bool RebuildPolygons = false, bool IsYieldData = false, LegendManager legendOverride = null)
        {
            List<Segment> segmentsToDraw;

            var legend = legendOverride ?? MapController.legendManager;

            if (RebuildPolygons || legend.LegendChanged)
            {
                legend.ResetLegendChanged();
                overlay.Polygons.Clear();
                _openGroups.Clear();
                segmentsToDraw = _segments.Where(s => s.Rate > NearZero).ToList();
                _lastDrawnSegmentIndex = _segments.Count;
            }
            else
            {
                segmentsToDraw = _segments
                    .Skip(_lastDrawnSegmentIndex)
                    .Where(s => s.Rate > NearZero)
                    .ToList();

                _lastDrawnSegmentIndex = _segments.Count;
            }

            PolyRates = new List<double>();
            if (overlay == null) return;

            lock (_lock)
            {
                var runs = segmentsToDraw
                    .GroupBy(s => s.RunId)
                    .OrderBy(g => g.Key);

                foreach (var run in runs)
                {
                    var segs = run.ToList();
                    if (segs.Count == 0) continue;

                    // Walk contiguous segments grouped by band index; a band is held until the rate is clearly past
                    // its edge, so a rate wobbling on an edge doesn't stripe the trail
                    _openGroups.TryGetValue(run.Key, out OpenGroup Open);
                    int Held = Open != null ? Open.Band : -1;
                    int i = 0;
                    while (i < segs.Count)
                    {
                        int j = i + 1;

                        int BandIndex = legend.BandIndexHeld(segs[i].Rate, Held);
                        Held = BandIndex;

                        while (j < segs.Count && legend.BandIndexHeld(segs[j].Rate, BandIndex) == BandIndex) j++;

                        // i..(j-1) is one contiguous band group. Live: when it goes on from the chain's last group drawn
                        // (same band), that polygon is drawn again with the new segments, so a stretch stays one polygon
                        // as in a rebuild (no seams between the pieces of each update)
                        List<Segment> Group;
                        if (i == 0 && Open != null && Open.Band == BandIndex && Open.Poly != null)
                        {
                            overlay.Polygons.Remove(Open.Poly);
                            Group = Open.Segs;
                            Group.AddRange(segs.GetRange(0, j));
                        }
                        else
                        {
                            Group = segs.GetRange(i, j - i);
                        }

                        PolyRates.Add(Group.Average(s => s.Rate));

                        GMapPolygon poly = GroupPolygon(Group, Palette.GetColor(BandIndex, IsYieldData));
                        overlay.Polygons.Add(poly);
                        Open = new OpenGroup { Band = BandIndex, Poly = poly, Segs = Group };

                        i = j;
                    }
                    _openGroups[run.Key] = Open;
                }
            }
        }

        // one band group's outline: left edge forward, right edge back
        private static GMapPolygon GroupPolygon(List<Segment> Group, Color BaseColor)
        {
            var leftChain = new List<PointLatLng>(Group.Count + 1);
            var rightChain = new List<PointLatLng>(Group.Count + 1);

            leftChain.Add(Group[0].PrevLeft);
            rightChain.Add(Group[0].PrevRight);
            foreach (Segment Sg in Group)
            {
                leftChain.Add(Sg.CurrLeft);
                rightChain.Add(Sg.CurrRight);
            }
            rightChain.Reverse();

            var polyPoints = new List<PointLatLng>(leftChain.Count + rightChain.Count + 1);
            polyPoints.AddRange(leftChain);
            polyPoints.AddRange(rightChain);
            polyPoints.Add(leftChain[0]);

            return new GMapPolygon(polyPoints, "swath_band")
            {
                Stroke = Pens.Transparent,
                Fill = new SolidBrush(BaseColor)
            };
        }

        public void Reset()
        {
            lock (_lock)
            {
                _segments.Clear();
                _lastDrawnSegmentIndex = 0;     // or the first new segments would be skipped as already drawn
                _hasPrev = false;
                _prev = new PointLatLng(0, 0);
                _runId = 0;
                _prevSpans.Clear();
                _openGroups.Clear();
            }
        }

        // spans: the shown product's sections on now (S9); null = the whole implementWidthMeters
        public void UpdateTrail(GMapOverlay overlay, IReadOnlyList<RateReading> readings, PointLatLng tractorPos, double headingDegrees,
            double implementWidthMeters, double? appliedOverride, int rateIndex, double extraSnapMeters = 0, List<TrailSpan> spans = null)
        {
            try
            {
                if (overlay != null && readings != null && readings.Count > 0)
                {
                    if (implementWidthMeters <= 0) implementWidthMeters = 0.01;
                    if (spans == null) spans = TrailSpan.Full(implementWidthMeters);

                    var last = readings.Last();

                    double currValue;
                    double appliedBase = (last.AppliedRates.Length > rateIndex) ? last.AppliedRates[rateIndex] : 0.0;
                    currValue = appliedOverride ?? appliedBase;

                    // Distance gate prevents trail bridging after relocation
                    double maxSnapMeters = 5.0 + Math.Max(0, extraSnapMeters);
                    double distToLast = DistanceMeters(tractorPos, last.Latitude, last.Longitude);

                    if (currValue > NearZero && distToLast <= maxSnapMeters)
                    {
                        AddPoint(tractorPos, headingDegrees, currValue, spans, maxSnapMeters);
                    }
                    else
                    {
                        Break();
                    }

                    List<double> temp = new List<double>();
                    DrawTrail(overlay, out temp);
                }
            }
            catch (Exception ex)
            {
                Props.WriteErrorLog("CoverageTrail/UpdateTrail: " + ex.Message);
            }
        }

        private static PointLatLng Offset(PointLatLng src, double eastMeters, double northMeters, double metersPerDegLng, double metersPerDegLat)
        {
            double dLng = eastMeters / metersPerDegLng;
            double dLat = northMeters / metersPerDegLat;
            return new PointLatLng(src.Lat + dLat, src.Lng + dLng);
        }

        // leftM / rightM: the strip's edges from the centre line, m, + = left (S7)
        private void ComputeCorners(PointLatLng prev, PointLatLng curr, double leftM, double rightM, out PointLatLng prevLeft,
                            out PointLatLng prevRight, out PointLatLng currLeft, out PointLatLng currRight)
        {
            if (leftM - rightM < 0.01)
            {
                double Mid = (leftM + rightM) / 2.0;
                leftM = Mid + 0.005;
                rightM = Mid - 0.005;
            }

            const double metersPerDegLat = 111320.0;
            double latRad = prev.Lat * Math.PI / 180.0;
            double metersPerDegLng = metersPerDegLat * Math.Cos(latRad);

            double dxMeters = (curr.Lng - prev.Lng) * metersPerDegLng;
            double dyMeters = (curr.Lat - prev.Lat) * metersPerDegLat;
            double len = Math.Sqrt(dxMeters * dxMeters + dyMeters * dyMeters);
            if (len < 1e-6) len = 1e-6;

            double ux = dxMeters / len;
            double uy = dyMeters / len;
            double px = -uy;
            double py = ux;

            prevLeft = Offset(prev, px * leftM, py * leftM, metersPerDegLng, metersPerDegLat);
            prevRight = Offset(prev, px * rightM, py * rightM, metersPerDegLng, metersPerDegLat);
            currLeft = Offset(curr, px * leftM, py * leftM, metersPerDegLng, metersPerDegLat);
            currRight = Offset(curr, px * rightM, py * rightM, metersPerDegLng, metersPerDegLat);
        }

        private double DistanceMeters(PointLatLng a, double bLat, double bLng)
        {
            const double metersPerDegLat = 111320.0;
            double latRad = a.Lat * Math.PI / 180.0;
            double metersPerDegLng = metersPerDegLat * Math.Cos(latRad);

            double dx = (bLng - a.Lng) * metersPerDegLng;
            double dy = (bLat - a.Lat) * metersPerDegLat;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private sealed class Segment
        {
            public PointLatLng Curr;
            public PointLatLng CurrLeft;
            public PointLatLng CurrRight;
            public double LeftM;
            public double RightM;
            public PointLatLng Prev;
            public PointLatLng PrevLeft;
            public PointLatLng PrevRight;
            public double Rate;
            public int RunId;
        }

        private sealed class OpenGroup
        {
            public int Band;
            public GMapPolygon Poly;
            public List<Segment> Segs;
        }

        private sealed class SpanRun
        {
            public TrailSpan Span;
            public int RunId;
        }
    }
}
