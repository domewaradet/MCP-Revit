using Autodesk.Revit.DB;
using System;
using System.Collections.Generic;

namespace RevitMcpAddin
{
    /// <summary>
    /// Finds a non-overlapping position for a tag relative to an element.
    ///
    /// Strategy:
    ///   1. Estimate the tag's bounding rectangle (fixed size based on view scale).
    ///   2. Try candidate offsets in priority order (↑ ↑↑ ↓ ← → diagonals …).
    ///   3. Return the first position whose tag rect does not intersect any
    ///      occupied rect (existing tags or element bounding boxes).
    /// </summary>
    public class TagPlacer
    {
        // ── State ─────────────────────────────────────────────────────────────

        /// <summary>All placed tag rectangles (in model feet).</summary>
        private readonly List<Rect2d> _occupied = new();

        // ── Tag size estimate ─────────────────────────────────────────────────

        // Typical tag is ~8 mm × 4 mm at 1:50 scale.
        // In model space (feet): 8mm at 1:50 → 400 mm → 1.31 ft wide.
        // We derive from view scale at runtime; fall back to constants below.
        private const double DefaultTagHalfW = 0.65;   // ft  ≈ 200 mm half-width
        private const double DefaultTagHalfH = 0.33;   // ft  ≈ 100 mm half-height

        private readonly double _halfW;
        private readonly double _halfH;

        // ── Constructor ───────────────────────────────────────────────────────

        /// <param name="viewScale">Revit view scale denominator (e.g. 50 for 1:50).
        /// Used to scale the tag size estimate to model units.</param>
        /// <param name="elementBBoxes">Bounding boxes of all elements in the view
        /// that the tags must not overlap.</param>
        public TagPlacer(int viewScale, IEnumerable<BoundingBoxXYZ> elementBBoxes)
        {
            // Scale tag size with the view scale (larger scale → smaller tag in model)
            double scale = Math.Max(viewScale, 10);
            // A tag face is roughly 10mm × 5mm on paper
            _halfW = (10.0 * scale / 1000.0) / 2.0 / 0.3048;   // mm → ft
            _halfH = ( 5.0 * scale / 1000.0) / 2.0 / 0.3048;

            // Clamp to reasonable bounds
            _halfW = Math.Max(DefaultTagHalfW * 0.3, Math.Min(_halfW, DefaultTagHalfW * 3));
            _halfH = Math.Max(DefaultTagHalfH * 0.3, Math.Min(_halfH, DefaultTagHalfH * 3));

            // Pre-populate occupied list with element bounding boxes
            foreach (var bb in elementBBoxes)
            {
                if (bb != null)
                    _occupied.Add(Rect2d.FromBBox(bb));
            }
        }

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Find a non-overlapping tag position for an element centred at
        /// <paramref name="elementCenter"/>, stepping away by
        /// <paramref name="baseOffsetFt"/> feet initially.
        /// </summary>
        public XYZ FindPosition(XYZ elementCenter, double baseOffsetFt)
        {
            // Candidate offsets in priority order (dx, dy) in feet
            var offsets = BuildOffsets(baseOffsetFt);

            foreach (var (dx, dy) in offsets)
            {
                var candidate = new XYZ(
                    elementCenter.X + dx,
                    elementCenter.Y + dy,
                    elementCenter.Z);

                var tagRect = new Rect2d(
                    candidate.X - _halfW, candidate.Y - _halfH,
                    candidate.X + _halfW, candidate.Y + _halfH);

                if (!Overlaps(tagRect))
                {
                    _occupied.Add(tagRect);
                    return candidate;
                }
            }

            // Fallback: just use default position above and mark it occupied
            var fallback = new XYZ(elementCenter.X, elementCenter.Y + baseOffsetFt, elementCenter.Z);
            _occupied.Add(new Rect2d(
                fallback.X - _halfW, fallback.Y - _halfH,
                fallback.X + _halfW, fallback.Y + _halfH));
            return fallback;
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static List<(double dx, double dy)> BuildOffsets(double d)
        {
            double d2 = d * 2;
            double d3 = d * 3;
            double d15 = d * 1.5;
            return new List<(double, double)>
            {
                (  0,  d  ),   // ↑  first choice
                (  0,  d2 ),   // ↑↑
                (  0, -d  ),   // ↓
                ( -d,  d  ),   // ←↑
                (  d,  d  ),   // →↑
                ( -d,  0  ),   // ←
                (  d,  0  ),   // →
                ( -d, -d  ),   // ←↓
                (  d, -d  ),   // →↓
                (  0,  d3 ),   // ↑↑↑
                (  0, -d2 ),   // ↓↓
                (-d2,  d  ),   // ←←↑
                ( d2,  d  ),   // →→↑
                (-d15, d15),
                ( d15, d15),
                (-d2,  0  ),
                ( d2,  0  ),
            };
        }

        private bool Overlaps(Rect2d r)
        {
            foreach (var o in _occupied)
            {
                if (r.Intersects(o)) return true;
            }
            return false;
        }

        // ── Rect2d ────────────────────────────────────────────────────────────

        public readonly struct Rect2d
        {
            public readonly double MinX, MinY, MaxX, MaxY;

            public Rect2d(double minX, double minY, double maxX, double maxY)
            {
                MinX = Math.Min(minX, maxX);
                MinY = Math.Min(minY, maxY);
                MaxX = Math.Max(minX, maxX);
                MaxY = Math.Max(minY, maxY);
            }

            public static Rect2d FromBBox(BoundingBoxXYZ bb) =>
                new(bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y);

            public bool Intersects(Rect2d other) =>
                !(other.MinX > MaxX || other.MaxX < MinX ||
                  other.MinY > MaxY || other.MaxY < MinY);
        }
    }
}
