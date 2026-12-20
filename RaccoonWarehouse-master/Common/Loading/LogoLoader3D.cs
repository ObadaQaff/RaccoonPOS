using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace RaccoonWarehouse.Common.Loading
{
    /// <summary>
    /// The two-piece "S" logo as a real 3D body that spins while the app is loading.
    /// Self-contained: the geometry is built in code, no image or external library.
    /// </summary>
    public sealed class LogoLoader3D : UserControl
    {
        private const double Depth = 38;          // thickness, in logo units (the logo is drawn in a 256 box)
        private const double SpinSeconds = 1.5;   // one full turn
        private const double PauseSeconds = 0.35; // rest facing forward between turns
        private const double PartDistance = 7;    // how far the two pieces move apart mid-turn
        private const int CurveSteps = 24;
        private const double Bevel = 4;           // radius of the rounded edge
        private const int BevelSteps = 5;

        private static readonly Color BlueColor = Color.FromRgb(0x1F, 0xA2, 0xF2);
        private static readonly Color GreenColor = Color.FromRgb(0x12, 0xC4, 0xA0);

        // Outlines in the logo's 256x256 drawing space (Y down).
        // A 2-value row is a straight line to that point; a 6-value row is a cubic Bezier.
        private static readonly double[] BlueStart = { 44, 100 };
        private static readonly double[][] BlueSegments =
        {
            new double[] { 44, 60, 75, 36, 115, 36 },
            new double[] { 195, 36 },
            new double[] { 210, 36, 216, 44, 214, 58 },
            new double[] { 211, 78, 200, 90, 185, 92 },
            new double[] { 133, 103 },
            new double[] { 150, 104, 172, 110, 186, 122 },
            new double[] { 165, 146, 135, 153, 100, 152 },
            new double[] { 65, 151, 44, 130, 44, 100 },
        };

        private static readonly double[] GreenStart = { 191, 126 };
        private static readonly double[][] GreenSegments =
        {
            new double[] { 205, 135, 216, 150, 216, 168 },
            new double[] { 216, 198, 192, 220, 155, 220 },
            new double[] { 62, 220 },
            new double[] { 46, 220, 38, 210, 40, 196 },
            new double[] { 43, 174, 62, 162, 100, 161 },
            new double[] { 138, 160, 170, 152, 191, 126 },
        };

        private readonly AxisAngleRotation3D _spin = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0);
        private readonly TranslateTransform3D _blueOffset = new TranslateTransform3D();
        private readonly TranslateTransform3D _greenOffset = new TranslateTransform3D();
        private bool _looping;

        /// <summary>
        /// True (default): spins continuously, as a loader. False: plays one spin when shown and then
        /// rests facing forward; call <see cref="SetBusy"/> to spin while work is in progress.
        /// </summary>
        public bool AutoSpin { get; set; } = true;

        public LogoLoader3D()
        {
            // A right-to-left window would mirror the 3D view and flip the "S".
            FlowDirection = FlowDirection.LeftToRight;
            IsHitTestVisible = false;
            Focusable = false;

            Content = BuildViewport();

            Loaded += (_, _) => StartAnimation(loop: AutoSpin);
            Unloaded += (_, _) => StopAnimation();
        }

        private Viewport3D BuildViewport()
        {
            var lights = new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(85, 85, 85)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(184, 184, 184), new Vector3D(-0.35, -0.55, -0.75)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(50, 50, 50), new Vector3D(0.6, 0.1, -0.5)));

            var logo = new Model3DGroup();
            logo.Children.Add(BuildPiece(BlueStart, BlueSegments, BlueColor, _blueOffset));
            logo.Children.Add(BuildPiece(GreenStart, GreenSegments, GreenColor, _greenOffset));

            // Spin first, then lean the top slightly toward the viewer.
            var transform = new Transform3DGroup();
            transform.Children.Add(new RotateTransform3D(_spin));
            transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 6)));
            logo.Transform = transform;

            var viewport = new Viewport3D
            {
                Camera = new PerspectiveCamera
                {
                    Position = new Point3D(0, 0, 460),
                    LookDirection = new Vector3D(0, 0, -1),
                    UpDirection = new Vector3D(0, 1, 0),
                    FieldOfView = 30,
                    NearPlaneDistance = 1,
                    FarPlaneDistance = 3000,
                },
            };
            viewport.Children.Add(new ModelVisual3D { Content = lights });
            viewport.Children.Add(new ModelVisual3D { Content = logo });
            return viewport;
        }

        private static GeometryModel3D BuildPiece(double[] start, double[][] segments, Color color, Transform3D offset)
        {
            var mesh = BuildMesh(BuildOutline(start, segments));
            mesh.Freeze();

            var material = new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), 60));
            material.Freeze();

            return new GeometryModel3D(mesh, material) { Transform = offset };
        }

        /// <summary>Starts or ends the continuous spin. Ending lets the current turn finish instead of snapping back.</summary>
        public void SetBusy(bool busy)
        {
            if (busy)
            {
                StartAnimation(loop: true);
                return;
            }

            if (!_looping)
                return;
            _looping = false;

            var angle = _spin.Angle % 360;
            var seconds = Math.Max(0.2, (360 - angle) / 360 * 0.9);
            var duration = new Duration(TimeSpan.FromSeconds(seconds));

            // FillBehavior.Stop: when the turn completes the values fall back to their resting state (0 = facing forward).
            _spin.BeginAnimation(AxisAngleRotation3D.AngleProperty, new DoubleAnimation(angle, 360, duration)
            {
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
            _blueOffset.BeginAnimation(TranslateTransform3D.OffsetYProperty,
                new DoubleAnimation(_blueOffset.OffsetY, 0, duration) { FillBehavior = FillBehavior.Stop });
            _greenOffset.BeginAnimation(TranslateTransform3D.OffsetYProperty,
                new DoubleAnimation(_greenOffset.OffsetY, 0, duration) { FillBehavior = FillBehavior.Stop });
        }

        private void StartAnimation(bool loop)
        {
            _looping = loop;
            var repeat = loop ? RepeatBehavior.Forever : new RepeatBehavior(1);
            var fill = loop ? FillBehavior.HoldEnd : FillBehavior.Stop;
            var total = new Duration(TimeSpan.FromSeconds(SpinSeconds + PauseSeconds));
            var half = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(SpinSeconds / 2));
            var end = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(SpinSeconds));
            var zero = KeyTime.FromTimeSpan(TimeSpan.Zero);

            var spin = new DoubleAnimationUsingKeyFrames { Duration = total, RepeatBehavior = repeat, FillBehavior = fill };
            spin.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, zero));
            spin.KeyFrames.Add(new EasingDoubleKeyFrame(360, end, new CubicEase { EasingMode = EasingMode.EaseInOut }));
            _spin.BeginAnimation(AxisAngleRotation3D.AngleProperty, spin);

            _blueOffset.BeginAnimation(TranslateTransform3D.OffsetYProperty, PartAnimation(PartDistance));
            _greenOffset.BeginAnimation(TranslateTransform3D.OffsetYProperty, PartAnimation(-PartDistance));

            DoubleAnimationUsingKeyFrames PartAnimation(double distance)
            {
                var part = new DoubleAnimationUsingKeyFrames { Duration = total, RepeatBehavior = repeat, FillBehavior = fill };
                part.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, zero));
                part.KeyFrames.Add(new EasingDoubleKeyFrame(distance, half, new SineEase { EasingMode = EasingMode.EaseInOut }));
                part.KeyFrames.Add(new EasingDoubleKeyFrame(0, end, new SineEase { EasingMode = EasingMode.EaseInOut }));
                return part;
            }
        }

        private void StopAnimation()
        {
            _looping = false;
            _spin.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
            _blueOffset.BeginAnimation(TranslateTransform3D.OffsetYProperty, null);
            _greenOffset.BeginAnimation(TranslateTransform3D.OffsetYProperty, null);
        }

        // ---- geometry ---------------------------------------------------------------

        /// <summary>Flattens the outline into points centred on the origin, Y up, counter-clockwise.</summary>
        private static List<Point> BuildOutline(double[] start, double[][] segments)
        {
            static Point Map(double x, double y) => new Point(x - 128, 128 - y);

            var points = new List<Point> { Map(start[0], start[1]) };
            var current = points[0];

            foreach (var s in segments)
            {
                if (s.Length == 2)
                {
                    current = Map(s[0], s[1]);
                    points.Add(current);
                    continue;
                }

                Point c1 = Map(s[0], s[1]), c2 = Map(s[2], s[3]), to = Map(s[4], s[5]);
                for (var i = 1; i <= CurveSteps; i++)
                {
                    double t = (double)i / CurveSteps, u = 1 - t;
                    double a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
                    points.Add(new Point(
                        a * current.X + b * c1.X + c * c2.X + d * to.X,
                        a * current.Y + b * c1.Y + c * c2.Y + d * to.Y));
                }
                current = to;
            }

            // Drop repeated points (the path closes on its own start).
            var clean = new List<Point>(points.Count);
            foreach (var p in points)
            {
                if (clean.Count == 0 || (p - clean[clean.Count - 1]).Length > 0.01)
                    clean.Add(p);
            }
            if (clean.Count > 1 && (clean[0] - clean[clean.Count - 1]).Length <= 0.01)
                clean.RemoveAt(clean.Count - 1);

            double area = 0;
            for (var i = 0; i < clean.Count; i++)
            {
                Point p = clean[i], q = clean[(i + 1) % clean.Count];
                area += p.X * q.Y - q.X * p.Y;
            }
            if (area < 0)
                clean.Reverse();

            return clean;
        }

        private static MeshGeometry3D BuildMesh(List<Point> outline)
        {
            var positions = new Point3DCollection();
            var normals = new Vector3DCollection();
            var indices = new Int32Collection();
            var count = outline.Count;
            var half = Depth / 2;
            var wall = half - Bevel; // the straight part of the side ends here; the rounded edge takes over

            // Outward direction of every edge, and for every point the direction to pull it inward
            // so the rounded edge keeps an even width around corners.
            var edgeNormals = new Vector[count];
            for (var i = 0; i < count; i++)
            {
                Point p = outline[i], q = outline[(i + 1) % count];
                var n = new Vector(q.Y - p.Y, p.X - q.X);
                n.Normalize();
                edgeNormals[i] = n;
            }

            var miters = new Vector[count];
            for (var i = 0; i < count; i++)
            {
                Vector before = edgeNormals[(i + count - 1) % count], after = edgeNormals[i];
                var m = before + after;
                if (m.Length < 1e-6)
                    m = after;
                m.Normalize();
                var cos = Math.Max(m.X * after.X + m.Y * after.Y, 0.4); // limits the pull at very sharp tips
                miters[i] = m / cos;
            }

            Point3D At(int i, double inset, double z) =>
                new Point3D(outline[i].X - miters[i].X * inset, outline[i].Y - miters[i].Y * inset, z);

            // Front and back faces, pulled in by the bevel radius. Both reuse the outline's triangles.
            for (var i = 0; i < count; i++)
            {
                positions.Add(At(i, Bevel, half));
                normals.Add(new Vector3D(0, 0, 1));
            }
            for (var i = 0; i < count; i++)
            {
                positions.Add(At(i, Bevel, -half));
                normals.Add(new Vector3D(0, 0, -1));
            }

            var triangles = Triangulate(outline);
            for (var i = 0; i + 2 < triangles.Count; i += 3)
            {
                indices.Add(triangles[i]);
                indices.Add(triangles[i + 1]);
                indices.Add(triangles[i + 2]);

                indices.Add(count + triangles[i]);
                indices.Add(count + triangles[i + 2]);
                indices.Add(count + triangles[i + 1]);
            }

            // One strip of quads around the body between two heights. "phi" is how far the surface
            // has turned from facing sideways (0) to facing front/back (90 degrees).
            void AddBand(double insetTop, double zTop, double phiTop,
                         double insetBottom, double zBottom, double phiBottom, double zSign)
            {
                double cosTop = Math.Cos(phiTop), sinTop = Math.Sin(phiTop) * zSign;
                double cosBottom = Math.Cos(phiBottom), sinBottom = Math.Sin(phiBottom) * zSign;

                for (var i = 0; i < count; i++)
                {
                    var j = (i + 1) % count;
                    var atP = Blend(edgeNormals[i], edgeNormals[(i + count - 1) % count]);
                    var atQ = Blend(edgeNormals[i], edgeNormals[j]);

                    var first = positions.Count;
                    positions.Add(At(i, insetTop, zTop));       normals.Add(new Vector3D(atP.X * cosTop, atP.Y * cosTop, sinTop));
                    positions.Add(At(j, insetTop, zTop));       normals.Add(new Vector3D(atQ.X * cosTop, atQ.Y * cosTop, sinTop));
                    positions.Add(At(j, insetBottom, zBottom)); normals.Add(new Vector3D(atQ.X * cosBottom, atQ.Y * cosBottom, sinBottom));
                    positions.Add(At(i, insetBottom, zBottom)); normals.Add(new Vector3D(atP.X * cosBottom, atP.Y * cosBottom, sinBottom));

                    indices.Add(first); indices.Add(first + 3); indices.Add(first + 2);
                    indices.Add(first); indices.Add(first + 2); indices.Add(first + 1);
                }
            }

            // Straight side wall.
            AddBand(0, wall, 0, 0, -wall, 0, 0);

            // Rounded edges: a quarter circle from the wall to each face.
            for (var k = 0; k < BevelSteps; k++)
            {
                double a = Math.PI / 2 * k / BevelSteps, b = Math.PI / 2 * (k + 1) / BevelSteps;
                double insetA = Bevel * (1 - Math.Cos(a)), insetB = Bevel * (1 - Math.Cos(b));
                double zA = wall + Bevel * Math.Sin(a), zB = wall + Bevel * Math.Sin(b);

                AddBand(insetB, zB, b, insetA, zA, a, 1);      // toward the front face
                AddBand(insetA, -zA, a, insetB, -zB, b, -1);   // toward the back face
            }

            return new MeshGeometry3D { Positions = positions, Normals = normals, TriangleIndices = indices };
        }

        private static Vector Blend(Vector edge, Vector neighbour)
        {
            if (edge.X * neighbour.X + edge.Y * neighbour.Y < 0.8)
                return edge; // a real corner: keep it sharp

            var sum = edge + neighbour;
            sum.Normalize();
            return sum;
        }

        /// <summary>Ear clipping for a simple counter-clockwise polygon. Returns point indices, three per triangle.</summary>
        private static List<int> Triangulate(List<Point> points)
        {
            var remaining = new List<int>(points.Count);
            for (var i = 0; i < points.Count; i++)
                remaining.Add(i);

            var triangles = new List<int>();

            while (remaining.Count > 3)
            {
                var clipped = false;

                for (var i = 0; i < remaining.Count; i++)
                {
                    int a = remaining[(i + remaining.Count - 1) % remaining.Count];
                    int b = remaining[i];
                    int c = remaining[(i + 1) % remaining.Count];

                    if (Cross(points[a], points[b], points[c]) <= 1e-9)
                        continue; // reflex or flat corner, not an ear

                    var blocked = false;
                    foreach (var k in remaining)
                    {
                        if (k == a || k == b || k == c)
                            continue;
                        if (Cross(points[a], points[b], points[k]) >= 0 &&
                            Cross(points[b], points[c], points[k]) >= 0 &&
                            Cross(points[c], points[a], points[k]) >= 0)
                        {
                            blocked = true;
                            break;
                        }
                    }
                    if (blocked)
                        continue;

                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    remaining.RemoveAt(i);
                    clipped = true;
                    break;
                }

                if (!clipped)
                {
                    // Only flat or degenerate corners are left: drop the flattest and carry on.
                    var flattest = 0;
                    var smallest = double.MaxValue;
                    for (var i = 0; i < remaining.Count; i++)
                    {
                        var value = Math.Abs(Cross(
                            points[remaining[(i + remaining.Count - 1) % remaining.Count]],
                            points[remaining[i]],
                            points[remaining[(i + 1) % remaining.Count]]));
                        if (value < smallest)
                        {
                            smallest = value;
                            flattest = i;
                        }
                    }
                    remaining.RemoveAt(flattest);
                }
            }

            if (remaining.Count == 3)
                triangles.AddRange(remaining);

            return triangles;
        }

        private static double Cross(Point a, Point b, Point c) =>
            (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    }
}
