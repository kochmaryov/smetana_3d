using SmetaNA.Core.Geometry;

namespace SmetaNA.Core.Inference;

/// <summary>
/// Inference-движок: по лучу выбора, снимку сцены, направляющим и модификаторам
/// выдаёт упорядоченные кандидаты привязок (задачи 2.4 и 2.6).
/// <para>
/// Порядок кандидатов: по убыванию приоритета (endpoint выше midpoint — см.
/// <see cref="SnapDefaults"/>), затем по убыванию уверенности (ближе к курсору),
/// затем по глубине (ближе к камере). Толеранс задаётся в пикселях экрана и
/// переводится в мировые единицы параметрами <see cref="InferenceViewport"/>.
/// </para>
/// <para>
/// Комбинированные привязки (точка + линейное ограничение) помечаются маркером
/// <see cref="SnapMarkerKind.LineAndPoint"/>, несут направление и вторичную точку
/// (якорь), их приоритет = приоритет точки + 1.
/// </para>
/// <para>
/// Движок чистый и без состояния: весь UI (отрисовка маркеров, VCB) — снаружи.
/// </para>
/// </summary>
public static class InferenceEngine
{
    /// <summary>Кандидаты привязок для запроса, отсортированные по убыванию предпочтительности.</summary>
    public static SnapResult Solve(SnapRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Viewport);
        ArgumentNullException.ThrowIfNull(request.Scene);
        ArgumentNullException.ThrowIfNull(request.Guides);

        if (!double.IsFinite(request.TolerancePx) || request.TolerancePx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Толеранс в пикселях должен быть положительным.");
        }

        return new Solver(request).Solve();
    }

    private sealed class Solver
    {
        /// <summary>Потолок направлений для ограничения «параллельно».</summary>
        private const int MaxReferenceDirections = 64;

        /// <summary>
        /// Потолок сегментов для перебора пар пересечений: вблизи курсора на плотных
        /// мешах их тысячи, а пары — квадратичный перебор. Сверх бюджета пересечения
        /// не ищутся (прочие привязки работают).
        /// </summary>
        private const int MaxIntersectionSegments = 256;

        /// <summary>Потолок рёбер-кандидатов «на ребре» и продолжений на один запрос.</summary>
        private const int MaxEdgeCandidates = 8;

        /// <summary>Потолок граней, проверяемых на пересечение с рёбрами рядом с курсором.</summary>
        private const int MaxIntersectionFaces = 64;

        /// <summary>Потолок направлений выравнивания от точки.</summary>
        private const int MaxFromPointDirections = 12;

        /// <summary>
        /// Запас радиуса отсева: луч курсора не совпадает с Forward, а тест —
        /// консервативное супермножество точного экранного фильтра.
        /// </summary>
        private const double SnapRadiusMargin = 2.0;

        private readonly SnapRequest _request;
        private readonly InferenceViewport _viewport;
        private readonly Vector2d _cursor;
        private readonly double _tolerancePx;
        private readonly Ray3d _ray;
        private readonly Vector3d _rayDirection;
        private readonly Vector3d? _anchor;
        private readonly Vector3d? _referencePoint;
        private readonly bool _pointsAllowed;
        private readonly HashSet<SnapType> _allowedLinear;
        private readonly double _snapRadiusPerDepth;
        private readonly double _snapRadiusWorld;

        private readonly List<SnapCandidate> _pointCandidates = [];
        private readonly List<SnapCandidate> _linearCandidates = [];
        private IReadOnlyList<Vector3d>? _referenceDirections;
        private readonly List<int> _indexHits = [];

        private List<SnapSegment>? _nearSegments;
        private List<SnapFace>? _nearFaces;

        public Solver(SnapRequest request)
        {
            _request = request;
            _viewport = request.Viewport;
            _cursor = request.CursorPx;
            _tolerancePx = request.TolerancePx;
            _ray = request.Ray;
            _rayDirection = request.Ray.Direction.Normalized();
            _anchor = request.Anchor;
            _referencePoint = request.ReferencePoint;
            ResolveModifiers(request.Modifiers, out _pointsAllowed, out _allowedLinear);

            // радиус толеранса линеен по глубине (перспектива) или постоянен (орто):
            // коэффициент считается один раз, чтобы не делить на каждый кандидат
            if (_viewport.Projection == InferenceProjection.Perspective)
            {
                Vector3d probe = _ray.Origin + _rayDirection;
                double depth = Math.Abs(_viewport.DepthOf(probe));
                _snapRadiusPerDepth = depth > 0
                    ? _viewport.WorldRadiusAt(probe, _tolerancePx) * SnapRadiusMargin / depth
                    : 0;
            }
            else
            {
                _snapRadiusWorld = _viewport.WorldRadiusAt(_ray.Origin, _tolerancePx) * SnapRadiusMargin;
            }
        }

        public SnapResult Solve()
        {
            if (_request.LockedCandidate is { } locked)
            {
                return new SnapResult([ResolveLocked(locked)]);
            }

            if (_pointsAllowed && (_request.Filter & SnapFilter.Points) != 0)
            {
                CollectPointCandidates();
            }

            if (_allowedLinear.Count > 0 && (_request.Filter & SnapFilter.Linear) != 0)
            {
                CollectLinearCandidates();
                CollectOnFaceAlongDirections();
                PromoteCombined();
                CollectExtensionCandidates();
            }

            List<SnapCandidate> accepted = [];
            accepted.AddRange(_pointCandidates);
            accepted.AddRange(_linearCandidates);
            accepted.RemoveAll(c => (SnapDefaults.FilterOf(c.Type) & _request.Filter) == 0);
            if (!_request.AllowInsideContainers)
            {
                // «Сквозь контейнеры» выключено: геометрия внутри групп/компонентов не участвует.
                accepted.RemoveAll(c => c.Entity.IsInContainer);
            }

            List<SnapCandidate> ordered = accepted
                .OrderByDescending(c => c.Priority)
                .ThenByDescending(c => c.Confidence)
                .ThenBy(c => _viewport.DepthOf(c.Point))
                .ThenBy(c => c.ScreenDistancePx)
                .ToList();

            ordered = ApplyDwellBoost(ordered);
            ApplyAngleSnapping(ordered);
            return new SnapResult(ApplyHysteresis(Dedupe(ordered)));
        }

        /// <summary>
        /// Удержание над точкой (R-37): если кандидат остаётся лучшим дольше
        /// <see cref="SnapDefaults.DwellPriorityMs"/>, он получает +50 к приоритету —
        /// можно выбрать «дальнюю» точку, не подводя курсор вплотную.
        /// </summary>
        private List<SnapCandidate> ApplyDwellBoost(List<SnapCandidate> ordered)
        {
            if (ordered.Count == 0
                || _request.PreviousBest is not { } previous
                || _request.PreviousBestAgeMs < _request.DwellPriorityMs)
            {
                return ordered;
            }

            int index = -1;
            for (int i = 0; i < ordered.Count; i++)
            {
                SnapCandidate candidate = ordered[i];
                if (candidate.Type != previous.Type
                    || _viewport.TryProject(candidate.Point) is not { } pixel
                    || (pixel - _cursor).Length() > _tolerancePx * SnapDefaults.DwellToleranceFactor)
                {
                    continue;
                }

                index = i;
                break;
            }

            if (index <= 0)
            {
                return ordered;
            }

            SnapCandidate boosted = ordered[index] with
            {
                Priority = ordered[index].Priority + SnapDefaults.DwellPriorityBonus,
            };

            if (boosted.Priority < ordered[0].Priority)
            {
                return ordered;
            }

            ordered.RemoveAt(index);
            ordered.Insert(0, boosted);
            return ordered;
        }

        /// <summary>
        /// Привязка углов к точности (Angle Snapping, §6.6): направление линейного
        /// кандидата округляется до кратного <see cref="SnapRequest.AnglePrecisionDeg"/>
        /// относительно оси +X в плоскости XY. Точные точечные привязки (без направления)
        /// и осевые направления не трогаются; точка пересчитывается на округлённую линию.
        /// </summary>
        private void ApplyAngleSnapping(List<SnapCandidate> candidates)
        {
            if (!_request.AngleSnappingEnabled || !(_request.AnglePrecisionDeg > 0))
            {
                return;
            }

            double step = _request.AnglePrecisionDeg * Math.PI / 180.0;
            for (int i = 0; i < candidates.Count; i++)
            {
                SnapCandidate candidate = candidates[i];
                if (candidate.Direction is not { } direction
                    || (SnapDefaults.FilterOf(candidate.Type) & SnapFilter.Linear) == 0)
                {
                    continue;
                }

                Vector3d dir = direction.Normalized();
                if (IsAxisAligned(dir))
                {
                    // Оси и осевые направления — точные, их не округляем.
                    continue;
                }

                if (Math.Abs(dir.Z) > 1e-9)
                {
                    // Направление вне плоскости XY (нормаль грани и т.п.) не округляем.
                    continue;
                }

                double angle = Math.Atan2(dir.Y, dir.X);
                double rounded = Math.Round(angle / step) * step;
                if (Math.Abs(rounded - angle) < 1e-12)
                {
                    continue;
                }

                Vector3d roundedDir = new(Math.Cos(rounded), Math.Sin(rounded), 0);
                Vector3d origin = candidate.ConstraintLine?.Origin ?? candidate.SecondaryPoint ?? _anchor ?? candidate.Point;
                if (!InferenceMath.TryClosestPointOnLineToRay(_ray, origin, roundedDir, out Vector3d point))
                {
                    continue;
                }

                candidates[i] = candidate with
                {
                    Direction = roundedDir,
                    Point = point,
                    ConstraintLine = candidate.ConstraintLine is { } line
                        ? new SnapLine(line.Origin, roundedDir)
                        : candidate.ConstraintLine,
                };
            }
        }

        /// <summary>
        /// Антимерцание (R-31): «свежий» кандидат удерживается, пока курсор рядом
        /// (1,5× толеранса) и новый лучший не лучше заметно — иначе привязки мигают
        /// при дрожании курсора у стыка рёбер.
        /// </summary>
        private List<SnapCandidate> ApplyHysteresis(List<SnapCandidate> ordered)
        {
            if (ordered.Count == 0
                || _request.PreviousBest is not { } previous
                || _request.PreviousBestAgeMs < 0
                || _request.PreviousBestAgeMs >= _request.HysteresisMs)
            {
                return ordered;
            }

            SnapCandidate current = ordered[0];
            if (current.Type == previous.Type && current.DegreesOfFreedom == previous.DegreesOfFreedom)
            {
                return ordered;
            }

            if (_viewport.TryProject(previous.Point) is not { } previousPx)
            {
                return ordered;
            }

            double previousDistancePx = (previousPx - _cursor).Length();
            if (previousDistancePx > _tolerancePx * SnapDefaults.DwellToleranceFactor)
            {
                return ordered;
            }

            bool substantiallyBetter = current.Priority >= previous.Priority + SnapDefaults.HysteresisPriorityDelta
                || current.ScreenDistancePx < previousDistancePx - SnapDefaults.SwitchDistancePx;
            if (substantiallyBetter)
            {
                return ordered;
            }

            ordered.Insert(0, previous);
            return ordered;
        }

        /// <summary>
        /// Зафиксированная привязка: точка возвращается как есть, направление
        /// скользит по своей линии за курсором (Shift в SketchUp).
        /// </summary>
        private SnapCandidate ResolveLocked(SnapCandidate locked)
        {
            if (locked.Direction is not Vector3d direction)
            {
                return locked with { IsLocked = true };
            }

            Vector3d origin = locked.ConstraintLine?.Origin ?? locked.SecondaryPoint ?? locked.Point;
            if (!InferenceMath.TryClosestPointOnLineToRay(_ray, origin, direction, out Vector3d point))
            {
                point = locked.Point;
            }

            return locked with
            {
                Point = point,
                Direction = direction.Normalized(),
                SecondaryPoint = locked.ConstraintLine?.Origin ?? locked.SecondaryPoint,
                DegreesOfFreedom = 1,
                IsLocked = true,
            };
        }

        private void CollectPointCandidates()
        {
            SnapFilter filter = _request.Filter;
            InferenceScene scene = _request.Scene;

            if ((filter & SnapFilter.Origin) != 0)
            {
                TryAddPoint(SnapType.Origin, Vector3d.Zero);
            }

            bool wantEndpoints = (filter & SnapFilter.Endpoints) != 0;
            bool wantMidpoints = (filter & SnapFilter.Midpoints) != 0;
            if (wantEndpoints || wantMidpoints)
            {
                // Одна дешёвая проверка сегмента на оба конца и середину: дорогая
                // проекция в пиксели выполняется только для сегментов у курсора
                // (на 200k рёбер иначе сотни тысяч проекций на событие).
                foreach (SnapSegment segment in NearSegments())
                {
                    if (!IsProjectedSegmentNearCursor(segment))
                    {
                        continue;
                    }

                    if (wantEndpoints)
                    {
                        SnapEntityRef vertex = segment.Entity with { Kind = SnapEntityKind.Vertex };
                        TryAddPoint(SnapType.Endpoint, segment.Start, vertex);
                        TryAddPoint(SnapType.Endpoint, segment.End, vertex);
                    }

                    if (wantMidpoints)
                    {
                        TryAddPoint(SnapType.Midpoint, segment.Midpoint, segment.Entity);
                    }
                }
            }

            if ((filter & SnapFilter.Midpoints) != 0)
            {
                foreach (SnapArcPoint arc in scene.ArcPoints)
                {
                    TryAddPoint(SnapType.ArcMidpoint, arc.Point, arc.Entity);
                }
            }

            if ((filter & SnapFilter.InstanceOrigins) != 0)
            {
                foreach (SnapInstanceOrigin instance in scene.InstanceOrigins)
                {
                    TryAddPoint(SnapType.InstanceOrigin, instance.Origin, instance.Entity);
                }
            }

            if ((filter & SnapFilter.SnapPoints) != 0)
            {
                foreach (SnapUserPoint snap in scene.UserSnaps)
                {
                    TryAddPoint(
                        SnapType.SnapPoint,
                        snap.Frame.Position,
                        snap.Entity,
                        frame: snap.Frame);
                }
            }

            if ((filter & SnapFilter.Centers) != 0)
            {
                foreach (SnapCircle circle in scene.Circles)
                {
                    TryAddPoint(SnapType.Center, circle.Center, circle.Entity);
                }

                foreach (SnapFace face in NearFaces())
                {
                    TryAddPoint(SnapType.Center, face.Centroid, face.Entity);
                }
            }

            if ((filter & SnapFilter.Guides) != 0)
            {
                foreach (SnapGuide guide in _request.Guides)
                {
                    if (InferenceMath.TryClosestPointOnLineToRay(_ray, guide.Point, guide.Direction, out Vector3d point))
                    {
                        TryAddPoint(SnapType.Guide, point, guide.Entity, degreesOfFreedom: 1);
                    }
                }
            }

            if ((filter & SnapFilter.Intersections) != 0)
            {
                CollectIntersections();
            }

            if ((filter & SnapFilter.OnFace) != 0)
            {
                foreach (SnapFace face in NearFaces())
                {
                    if (!face.TryIntersect(_ray, out Vector3d hit))
                    {
                        continue;
                    }

                    // точка вне описанной сферы контура заведомо не на грани;
                    // без отсева дорогая проверка принадлежности бежит по всем граням
                    Vector3d fromCentroid = hit - face.Centroid;
                    if (fromCentroid.LengthSquared() > face.BoundingRadius * face.BoundingRadius)
                    {
                        continue;
                    }

                    if (face.Contains(hit, WorldTolerance(hit)))
                    {
                        TryAddPoint(SnapType.OnFace, hit, face.Entity, degreesOfFreedom: 2, highlightFace: face);
                    }
                }
            }

            if ((filter & SnapFilter.OnEdges) != 0)
            {
                CollectOnEdgeCandidates();
            }

            if ((filter & SnapFilter.Grid) != 0)
            {
                CollectGridCandidate();
            }
        }

        private void CollectIntersections()
        {
            // Кандидат-пересечение принимается только в пределах толеранса от курсора,
            // а проекция сохраняет прямые: пересечение двух сегментов может быть принято
            // лишь если оба сегмента проходят рядом с курсором. Без отсечки перебор пар
            // O(n²) над сценой с сотнями тысяч рёбер намертво вешает UI.
            List<SnapSegment> segments = new();
            foreach (SnapSegment segment in NearSegments())
            {
                if (IsProjectedSegmentNearCursor(segment))
                {
                    segments.Add(segment);
                    if (segments.Count >= MaxIntersectionSegments)
                    {
                        break;
                    }
                }
            }

            IReadOnlyList<SnapGuide> guides = _request.Guides;

            for (int i = 0; i < segments.Count; i++)
            {
                SnapSegment a = segments[i];
                // Допуск считается один раз на сегмент: WorldTolerance — дорогая
                // операция (проекция), а пар до 32k.
                double tolerance = WorldTolerance(a.Midpoint);

                for (int j = i + 1; j < segments.Count; j++)
                {
                    SnapSegment b = segments[j];
                    if (!BoundsOverlap(a, b, tolerance) || SharesEndpoint(a, b))
                    {
                        continue;
                    }

                    if (InferenceMath.TryIntersectSegmentSegment(
                        a.Start, a.End, b.Start, b.End, tolerance, out Vector3d point))
                    {
                        TryAddPoint(SnapType.Intersection, point);
                    }
                }

                foreach (SnapGuide guide in guides)
                {
                    if (InferenceMath.TryIntersectSegmentLine(
                        a.Start, a.End, guide.Point, guide.Direction,
                        tolerance, out Vector3d point))
                    {
                        TryAddPoint(SnapType.Intersection, point);
                    }
                }
            }

            for (int i = 0; i < guides.Count; i++)
            {
                for (int j = i + 1; j < guides.Count; j++)
                {
                    if (InferenceMath.TryIntersectLines(
                        guides[i].Point, guides[i].Direction,
                        guides[j].Point, guides[j].Direction,
                        WorldTolerance(guides[i].Point), out Vector3d point))
                    {
                        TryAddPoint(SnapType.Intersection, point);
                    }
                }
            }

            CollectSegmentFaceIntersections(segments);
        }

        /// <summary>
        /// Пересечение ребра с гранью (R-6): ребро пересекает плоскость грани внутри её
        /// контура. Пары отсекаются экранными bbox, поэтому стоимость линейна по числу
        /// сегментов рядом с курсором и граней вблизи него.
        /// </summary>
        private void CollectSegmentFaceIntersections(List<SnapSegment> segments)
        {
            if (segments.Count == 0)
            {
                return;
            }

            List<SnapFace> faces = new();
            foreach (SnapFace face in NearFaces())
            {
                if (IsProjectedFaceNearCursor(face))
                {
                    faces.Add(face);
                    if (faces.Count >= MaxIntersectionFaces)
                    {
                        break;
                    }
                }
            }

            foreach (SnapFace face in faces)
            {
                double tolerance = WorldTolerance(face.Centroid);
                foreach (SnapSegment segment in segments)
                {
                    if (!SegmentFaceBoundsOverlap(segment, face, tolerance))
                    {
                        continue;
                    }

                    double denominator = Vector3d.Dot(segment.Direction, face.Normal);
                    if (Math.Abs(denominator) <= 1e-12)
                    {
                        continue;
                    }

                    double t = Vector3d.Dot(face.Centroid - segment.Start, face.Normal) / denominator;
                    if (t <= 0 || t >= segment.Length)
                    {
                        continue;
                    }

                    Vector3d point = segment.Start + segment.Direction * t;
                    Vector3d fromCentroid = point - face.Centroid;
                    if (fromCentroid.LengthSquared() > face.BoundingRadius * face.BoundingRadius)
                    {
                        continue;
                    }

                    if (!face.Contains(point, tolerance) || !IsWithinSnapRadius(point))
                    {
                        continue;
                    }

                    TryAddPoint(SnapType.Intersection, point, entity: face.Entity);
                }
            }
        }

        private void CollectLinearCandidates()
        {
            Vector3d basis = _anchor ?? Vector3d.Zero;

            if (_allowedLinear.Contains(SnapType.AxisInstanceX))
            {
                foreach (SnapInstanceOrigin instance in _request.Scene.InstanceOrigins)
                {
                    TryAddLinear(SnapType.AxisInstanceX, instance.Origin, instance.AxisX, entity: instance.Entity);
                }
            }

            if (_allowedLinear.Contains(SnapType.AxisInstanceY))
            {
                foreach (SnapInstanceOrigin instance in _request.Scene.InstanceOrigins)
                {
                    TryAddLinear(SnapType.AxisInstanceY, instance.Origin, instance.AxisY, entity: instance.Entity);
                }
            }

            if (_allowedLinear.Contains(SnapType.AxisInstanceZ))
            {
                foreach (SnapInstanceOrigin instance in _request.Scene.InstanceOrigins)
                {
                    TryAddLinear(SnapType.AxisInstanceZ, instance.Origin, instance.AxisZ, entity: instance.Entity);
                }
            }

            if (_allowedLinear.Contains(SnapType.AxisX))
            {
                TryAddLinear(SnapType.AxisX, basis, Vector3d.UnitX);
            }

            if (_allowedLinear.Contains(SnapType.AxisY))
            {
                TryAddLinear(SnapType.AxisY, basis, Vector3d.UnitY);
            }

            if (_allowedLinear.Contains(SnapType.AxisZ))
            {
                TryAddLinear(SnapType.AxisZ, basis, Vector3d.UnitZ);
            }

            if (_anchor is not Vector3d anchor)
            {
                return;
            }

            if (_allowedLinear.Contains(SnapType.Parallel))
            {
                foreach (Vector3d direction in ReferenceDirections)
                {
                    TryAddLinear(SnapType.Parallel, anchor, direction);
                }
            }

            if (_allowedLinear.Contains(SnapType.Perpendicular))
            {
                // Кандидат — основание перпендикуляра на бесконечной прямой ребра,
                // оно может лежать вне самого ребра, поэтому индекс по AABB рёбер
                // здесь неприменим: отбор только по дешёвому мировому тесту.
                foreach (SnapSegment segment in _request.Scene.SegmentsArray)
                {
                    TryAddPerpendicular(segment.Start, segment.Direction, anchor);
                }

                foreach (SnapGuide guide in _request.Guides)
                {
                    TryAddPerpendicular(guide.Point, guide.Direction, anchor);
                }
            }

            if (_allowedLinear.Contains(SnapType.Tangent))
            {
                foreach (SnapCircle circle in _request.Scene.Circles)
                {
                    double planeTolerance = WorldTolerance(circle.Center);
                    if (InferenceMath.TryTangentPoints(
                        anchor, circle.Center, circle.Normal, circle.Radius, planeTolerance,
                        out Vector3d first, out Vector3d second))
                    {
                        TryAddTangent(first, anchor);
                        TryAddTangent(second, anchor);
                    }
                }
            }
        }

        private void CollectOnFaceAlongDirections()
        {
            if (_anchor is not Vector3d anchor)
            {
                return;
            }

            // Точка ограничения лежит на грани, поэтому её проекция попадает в экранный
            // bbox грани: дальше рассматриваются только грани вблизи курсора — перебор
            // «направление × все грани» недопустим для сцен с сотнями тысяч треугольников.
            List<SnapFace> faces = new();
            foreach (SnapFace face in NearFaces())
            {
                if (IsProjectedFaceNearCursor(face))
                {
                    faces.Add(face);
                }
            }

            foreach ((SnapType type, Vector3d direction) in EnumerateConstraintDirections())
            {
                foreach (SnapFace face in faces)
                {
                    double denominator = Vector3d.Dot(direction, face.Normal);
                    if (Math.Abs(denominator) <= 1e-12)
                    {
                        continue;
                    }

                    double t = Vector3d.Dot(face.Ring[0] - anchor, face.Normal) / denominator;
                    Vector3d point = anchor + direction * t;
                    if ((point - anchor).LengthSquared() <= 0)
                    {
                        continue;
                    }

                    Vector3d fromCentroid = point - face.Centroid;
                    if (fromCentroid.LengthSquared() > face.BoundingRadius * face.BoundingRadius)
                    {
                        continue;
                    }

                    if (!IsWithinSnapRadius(point) || !face.Contains(point, WorldTolerance(point)))
                    {
                        continue;
                    }

                    TryAddLinearPoint(
                        type, point, direction,
                        priority: SnapDefaults.OnFacePriority + 1,
                        marker: SnapMarkerKind.LineAndPoint);
                }
            }
        }

        /// <summary>
        /// Комбинирование: линейное ограничение, проходящее через точечную привязку
        /// (точки совпадают в пределах половины толеранса по экрану), становится
        /// комбинированным кандидатом с приоритетом точки + 1.
        /// </summary>
        private void PromoteCombined()
        {
            if (_anchor is null)
            {
                return;
            }

            for (int i = 0; i < _linearCandidates.Count; i++)
            {
                SnapCandidate linear = _linearCandidates[i];
                int promotedPriority = linear.Priority;
                int promotedDof = linear.DegreesOfFreedom;
                bool promoted = false;
                SnapCandidate? promotedFrom = null;

                foreach (SnapCandidate point in _pointCandidates)
                {
                    if (!AreCoincident(linear.Point, point.Point))
                    {
                        continue;
                    }

                    promoted = true;
                    promotedDof = Math.Min(promotedDof, point.DegreesOfFreedom);
                    if (promotedFrom is null || point.Priority > promotedFrom.Priority)
                    {
                        promotedFrom = point;
                    }

                    promotedPriority = Math.Max(promotedPriority, point.Priority + 1);
                }

                if (promoted)
                {
                    // Комбинированная привязка наследует источник и кадр точки:
                    // оверлею нужна подсветка, а snap-to-snap — ориентация.
                    _linearCandidates[i] = linear with
                    {
                        Priority = promotedPriority,
                        Marker = SnapMarkerKind.LineAndPoint,
                        DegreesOfFreedom = promotedDof,
                        Entity = promotedFrom is { } source && !source.Entity.IsEmpty
                            ? source.Entity
                            : linear.Entity,
                        Frame = promotedFrom?.Frame,
                    };
                }
            }
        }

        private void CollectOnEdgeCandidates()
        {
            bool withDirection = _allowedLinear.Count > 0;
            int added = 0;
            foreach (SnapSegment segment in NearSegments())
            {
                if (added >= MaxEdgeCandidates)
                {
                    break;
                }

                if (!IsProjectedSegmentNearCursor(segment)
                    || !InferenceMath.TryClosestPointOnLineToRay(
                        _ray, segment.Start, segment.Direction, out Vector3d onLine))
                {
                    continue;
                }

                Vector3d point = segment.ClosestPoint(onLine);
                if (!TryMeasure(point, out double screenDistance))
                {
                    continue;
                }

                _pointCandidates.Add(new SnapCandidate(
                    SnapType.OnEdge,
                    point,
                    Confidence(screenDistance),
                    SnapDefaults.OnEdgePriority,
                    SnapMarkerKind.Square)
                {
                    Direction = withDirection ? segment.Direction : null,
                    Entity = segment.Entity,
                    DegreesOfFreedom = 1,
                    HighlightSegment = segment,
                    ScreenDistancePx = screenDistance,
                });
                added++;
            }
        }

        private void CollectExtensionCandidates()
        {
            if (_allowedLinear.Contains(SnapType.ExtendEdge))
            {
                CollectExtendEdgeCandidates();
            }

            if (_allowedLinear.Contains(SnapType.FromPoint))
            {
                CollectFromPointCandidates();
            }

            if (_allowedLinear.Contains(SnapType.PerpendicularToFace))
            {
                CollectPerpendicularToFaceCandidates();
            }

            if (_allowedLinear.Contains(SnapType.TangentAtVertex))
            {
                CollectTangentAtVertexCandidates();
            }
        }

        /// <summary>
        /// Касательная в вершине ранее нарисованной дуги (R-34): линия касательной
        /// дуги, проведённой через её концевую вершину.
        /// </summary>
        private void CollectTangentAtVertexCandidates()
        {
            foreach (SnapArcTangent tangent in _request.Scene.ArcTangents)
            {
                TryAddLinear(
                    SnapType.TangentAtVertex,
                    tangent.Point,
                    tangent.Direction,
                    entity: tangent.Entity);
            }
        }

        /// <summary>
        /// Перпендикуляр к грани (R-33): от опорной точки по нормали грани под
        /// курсором — так строят «вверх» от наклонной поверхности.
        /// </summary>
        private void CollectPerpendicularToFaceCandidates()
        {
            if (_anchor is not Vector3d anchor)
            {
                return;
            }

            SnapFace? hovered = null;
            double closestDepth = double.PositiveInfinity;
            foreach (SnapFace face in NearFaces())
            {
                if (!face.TryIntersect(_ray, out Vector3d hit))
                {
                    continue;
                }

                Vector3d fromCentroid = hit - face.Centroid;
                if (fromCentroid.LengthSquared() > face.BoundingRadius * face.BoundingRadius
                    || !face.Contains(hit, WorldTolerance(hit)))
                {
                    continue;
                }

                double depth = _viewport.DepthOf(hit);
                if (depth < closestDepth)
                {
                    closestDepth = depth;
                    hovered = face;
                }
            }

            if (hovered is null)
            {
                return;
            }

            TryAddLinear(
                SnapType.PerpendicularToFace,
                anchor,
                hovered.Normal,
                entity: hovered.Entity);
        }

        private void CollectExtendEdgeCandidates()
        {
            int added = 0;
            foreach (SnapSegment segment in NearSegments())
            {
                if (added >= MaxEdgeCandidates)
                {
                    break;
                }

                if (!IsProjectedSegmentNearCursor(segment)
                    || !InferenceMath.TryClosestPointOnLineToRay(
                        _ray, segment.Start, segment.Direction, out Vector3d onLine))
                {
                    continue;
                }

                double along = Vector3d.Dot(onLine - segment.Start, segment.Direction);
                if (along >= 0 && along <= segment.Length)
                {
                    continue;
                }

                if (!TryMeasure(onLine, out double screenDistance))
                {
                    continue;
                }

                _linearCandidates.Add(new SnapCandidate(
                    SnapType.ExtendEdge,
                    onLine,
                    Confidence(screenDistance),
                    SnapDefaults.ExtendEdgePriority,
                    SnapMarkerKind.Line)
                {
                    Direction = segment.Direction,
                    SecondaryPoint = along < 0 ? segment.Start : segment.End,
                    Entity = segment.Entity,
                    DegreesOfFreedom = 1,
                    ConstraintLine = new SnapLine(segment.Start, segment.Direction),
                    HighlightSegment = segment,
                    ScreenDistancePx = screenDistance,
                });
                added++;
            }
        }

        private void CollectFromPointCandidates()
        {
            if (_referencePoint is not Vector3d reference)
            {
                return;
            }

            if (_anchor is Vector3d anchor && (anchor - reference).LengthSquared() <= 1e-18)
            {
                // Линия через опорную точку уже построена осями или параллелями.
                return;
            }

            int added = 0;
            foreach (Vector3d direction in EnumerateFromPointDirections())
            {
                if (added >= MaxFromPointDirections)
                {
                    break;
                }

                if (!InferenceMath.TryClosestPointOnLineToRay(_ray, reference, direction, out Vector3d point)
                    || !TryMeasure(point, out double screenDistance))
                {
                    continue;
                }

                _linearCandidates.Add(new SnapCandidate(
                    SnapType.FromPoint,
                    point,
                    Confidence(screenDistance),
                    SnapDefaults.FromPointPriority,
                    SnapMarkerKind.Line)
                {
                    Direction = direction,
                    SecondaryPoint = reference,
                    DegreesOfFreedom = 1,
                    ConstraintLine = new SnapLine(reference, direction),
                    ScreenDistancePx = screenDistance,
                });
                added++;
            }
        }

        private IEnumerable<Vector3d> EnumerateFromPointDirections()
        {
            yield return Vector3d.UnitX;
            yield return Vector3d.UnitY;
            yield return Vector3d.UnitZ;

            int count = 0;
            foreach (Vector3d direction in ReferenceDirections)
            {
                if (IsAxisAligned(direction))
                {
                    continue;
                }

                if (count++ >= MaxFromPointDirections)
                {
                    yield break;
                }

                yield return direction;
            }
        }

        private static bool IsAxisAligned(Vector3d direction)
        {
            Vector3d normalized = direction.Normalized();
            return Math.Abs(Math.Abs(normalized.X) - 1) <= 1e-9
                || Math.Abs(Math.Abs(normalized.Y) - 1) <= 1e-9
                || Math.Abs(Math.Abs(normalized.Z) - 1) <= 1e-9;
        }

        private void CollectGridCandidate()
        {
            if (_request.Grid is not { IsEnabled: true } grid)
            {
                return;
            }

            Vector3d normal = grid.Normal;
            double denominator = Vector3d.Dot(_rayDirection, normal);
            if (Math.Abs(denominator) <= 1e-12)
            {
                return;
            }

            double distance = Vector3d.Dot(grid.Origin - _ray.Origin, normal) / denominator;
            if (distance <= 0 && _viewport.Projection == InferenceProjection.Perspective)
            {
                return;
            }

            Vector3d hit = _ray.PointAt(distance);
            Vector3d offset = hit - grid.Origin;
            double u = Math.Round(Vector3d.Dot(offset, grid.AxisU) / grid.Step) * grid.Step;
            double v = Math.Round(Vector3d.Dot(offset, grid.AxisV) / grid.Step) * grid.Step;
            Vector3d point = grid.Origin + grid.AxisU * u + grid.AxisV * v;

            if (_viewport.TryProject(point) is not { } projected)
            {
                return;
            }

            double screenDistance = Vector2d.Distance(projected, _cursor);
            if (screenDistance > grid.TolerancePx)
            {
                return;
            }

            _pointCandidates.Add(new SnapCandidate(
                SnapType.Grid,
                point,
                InferenceMath.Clamp01(1.0 - (screenDistance / grid.TolerancePx)),
                SnapDefaults.GridPriority,
                SnapMarkerKind.Cross)
            {
                Entity = new SnapEntityRef(null, SnapEntityKind.Grid, null, null),
                DegreesOfFreedom = 2,
                ScreenDistancePx = screenDistance,
            });
        }

        private bool AreCoincident(Vector3d a, Vector3d b)
        {
            // дешёвый мировой предфильтр: совпадающие по экрану точки заведомо близки
            // в мире (радиус толеранса на глубине точки)
            if (_viewport.Projection == InferenceProjection.Perspective && _viewport.DepthOf(a) <= 0)
            {
                return (a - b).LengthSquared() <= 0;
            }

            double radius = (_viewport.Projection == InferenceProjection.Perspective
                ? _snapRadiusPerDepth * _viewport.DepthOf(a)
                : _snapRadiusWorld) + 1.0;
            if ((a - b).LengthSquared() > radius * radius)
            {
                return false;
            }

            Vector2d? projectedA = _viewport.TryProject(a);
            Vector2d? projectedB = _viewport.TryProject(b);
            if (projectedA is null || projectedB is null)
            {
                return (a - b).LengthSquared() <= 0;
            }

            return Vector2d.Distance(projectedA.Value, projectedB.Value) <= _tolerancePx * 0.5;
        }

        private void TryAddPoint(
            SnapType type,
            Vector3d point,
            SnapEntityRef entity = default,
            int degreesOfFreedom = 0,
            SnapFace? highlightFace = null,
            SnapFrame? frame = null)
        {
            if (!TryMeasure(point, out double screenDistance))
            {
                return;
            }

            _pointCandidates.Add(new SnapCandidate(
                type,
                point,
                Confidence(screenDistance),
                SnapDefaults.PriorityOf(type),
                SnapDefaults.MarkerOf(type))
            {
                Entity = entity,
                DegreesOfFreedom = degreesOfFreedom,
                HighlightFace = highlightFace,
                ScreenDistancePx = screenDistance,
                Frame = frame,
            });
        }

        private void TryAddLinear(
            SnapType type,
            Vector3d lineBasis,
            Vector3d direction,
            int? priority = null,
            SnapMarkerKind? marker = null,
            SnapEntityRef entity = default)
        {
            Vector3d dir = direction.Normalized();
            if (!InferenceMath.TryClosestPointOnLineToRay(_ray, lineBasis, dir, out Vector3d point))
            {
                return;
            }

            TryAddLinearPoint(type, point, dir, priority, marker, entity);
        }

        private void TryAddLinearPoint(
            SnapType type,
            Vector3d point,
            Vector3d direction,
            int? priority = null,
            SnapMarkerKind? marker = null,
            SnapEntityRef entity = default)
        {
            if (!TryMeasure(point, out double screenDistance))
            {
                return;
            }

            _linearCandidates.Add(new SnapCandidate(
                type,
                point,
                Confidence(screenDistance),
                priority ?? SnapDefaults.PriorityOf(type),
                marker ?? SnapDefaults.MarkerOf(type))
            {
                Direction = direction.Normalized(),
                SecondaryPoint = _anchor,
                Entity = entity,
                DegreesOfFreedom = 1,
                ScreenDistancePx = screenDistance,
            });
        }

        private void TryAddPerpendicular(Vector3d linePoint, Vector3d lineDirection, Vector3d anchor)
        {
            Vector3d foot = InferenceMath.ClosestPointOnLine(linePoint, lineDirection, anchor);
            Vector3d offset = foot - anchor;
            if (offset.LengthSquared() <= 0)
            {
                return;
            }

            if (!TryMeasure(foot, out double screenDistance))
            {
                return;
            }

            _linearCandidates.Add(new SnapCandidate(
                SnapType.Perpendicular,
                foot,
                Confidence(screenDistance),
                SnapDefaults.PriorityOf(SnapType.Perpendicular),
                SnapDefaults.MarkerOf(SnapType.Perpendicular))
            {
                Direction = offset.Normalized(),
                SecondaryPoint = anchor,
                DegreesOfFreedom = 1,
                ScreenDistancePx = screenDistance,
            });
        }

        private void TryAddTangent(Vector3d point, Vector3d anchor)
        {
            if (!TryMeasure(point, out double screenDistance))
            {
                return;
            }

            Vector3d offset = point - anchor;
            if (offset.LengthSquared() <= 0)
            {
                return;
            }

            _linearCandidates.Add(new SnapCandidate(
                SnapType.Tangent,
                point,
                Confidence(screenDistance),
                SnapDefaults.PriorityOf(SnapType.Tangent),
                SnapDefaults.MarkerOf(SnapType.Tangent))
            {
                Direction = offset.Normalized(),
                SecondaryPoint = anchor,
                DegreesOfFreedom = 1,
                ScreenDistancePx = screenDistance,
            });
        }

        /// <summary>
        /// Направления для параллельных ограничений (кэшируются на запрос): уникальные
        /// направления рёбер и направляющих. Их количество ограничено: на плотных мешах
        /// уникальных направлений сотни тысяч, а ограничение «параллельно» строится по
        /// каждому. Сначала берутся направления геометрии у курсора (как в SketchUp),
        /// остальные — по порядку снимка.
        /// </summary>
        private IReadOnlyList<Vector3d> ReferenceDirections
            => _referenceDirections ??= CollectReferenceDirections();

        private List<Vector3d> CollectReferenceDirections()
        {
            var seen = new HashSet<(long X, long Y, long Z)>();
            List<Vector3d> ordered = new(MaxReferenceDirections + _request.Guides.Count);
            List<Vector3d> others = new();

            foreach (SnapGuide guide in _request.Guides)
            {
                if (seen.Add(DirectionKey(guide.Direction)))
                {
                    ordered.Add(guide.Direction);
                }
            }

            foreach (SnapSegment segment in _request.Scene.SegmentsArray)
            {
                Vector3d direction = segment.Direction;
                if (!seen.Add(DirectionKey(direction)))
                {
                    continue;
                }

                if (IsWithinSnapRadius(segment.Midpoint))
                {
                    if (ordered.Count < MaxReferenceDirections)
                    {
                        ordered.Add(direction);
                    }
                }
                else
                {
                    others.Add(direction);
                }
            }

            foreach (Vector3d direction in others)
            {
                if (ordered.Count >= MaxReferenceDirections)
                {
                    break;
                }

                ordered.Add(direction);
            }

            return ordered;
        }

        /// <summary>Все направления линейных ограничений (оси и параллели) для комбинирования с гранями.</summary>
        private IEnumerable<(SnapType Type, Vector3d Direction)> EnumerateConstraintDirections()
        {
            if (_allowedLinear.Contains(SnapType.AxisX))
            {
                yield return (SnapType.AxisX, Vector3d.UnitX);
            }

            if (_allowedLinear.Contains(SnapType.AxisY))
            {
                yield return (SnapType.AxisY, Vector3d.UnitY);
            }

            if (_allowedLinear.Contains(SnapType.AxisZ))
            {
                yield return (SnapType.AxisZ, Vector3d.UnitZ);
            }

            if (!_allowedLinear.Contains(SnapType.Parallel))
            {
                yield break;
            }

            foreach (Vector3d direction in ReferenceDirections)
            {
                yield return (SnapType.Parallel, direction);
            }
        }

        /// <summary>
        /// Экранный сегмент проходит в пределах толеранса от курсора. Проекция
        /// сохраняет прямые, поэтому сегмент, чья проекция не подходит курсору,
        /// не может содержать принимаемую точку пересечения. Отсев — конусный, с
        /// запасом половины длины сегмента (супермножество точного экранного теста).
        /// </summary>
        private bool IsProjectedSegmentNearCursor(SnapSegment segment)
            => IsWithinSnapRadius(segment.Midpoint, segment.Length * 0.5);

        /// <summary>
        /// Рёбра вблизи курсора: BVH базового снимка (S11) плюс сегменты
        /// предпросмотра, добавленные <see cref="InferenceScene.WithExtra"/>.
        /// Надмножество прежнего полного перебора — точные фильтры ниже не меняются.
        /// </summary>
        private List<SnapSegment> NearSegments()
        {
            if (_nearSegments is { } cached)
            {
                return cached;
            }

            InferenceScene scene = _request.Scene;
            InferenceScene root = scene.BaseScene ?? scene;
            InferenceSpatialIndex index = root.SegmentIndex ??= BuildSegmentIndex(root);

            _indexHits.Clear();
            index.Query(_ray, _snapRadiusPerDepth, _snapRadiusWorld, _indexHits);

            SnapSegment[] segments = root.SegmentsArray;
            var result = new List<SnapSegment>(_indexHits.Count + scene.ExtraSegments.Count);
            foreach (int position in _indexHits)
            {
                result.Add(segments[position]);
            }

            result.AddRange(scene.ExtraSegments);
            _nearSegments = result;
            return result;
        }

        /// <summary>Грани вблизи курсора: BVH базового снимка (S11).</summary>
        private List<SnapFace> NearFaces()
        {
            if (_nearFaces is { } cached)
            {
                return cached;
            }

            InferenceScene scene = _request.Scene;
            InferenceScene root = scene.BaseScene ?? scene;
            InferenceSpatialIndex index = root.FaceIndex ??= BuildFaceIndex(root);

            _indexHits.Clear();
            index.Query(_ray, _snapRadiusPerDepth, _snapRadiusWorld, _indexHits);

            SnapFace[] faces = root.FacesArray;
            var result = new List<SnapFace>(_indexHits.Count);
            foreach (int position in _indexHits)
            {
                result.Add(faces[position]);
            }

            _nearFaces = result;
            return result;
        }

        private static InferenceSpatialIndex BuildSegmentIndex(InferenceScene scene)
        {
            SnapSegment[] segments = scene.SegmentsArray;
            var boxes = new BoundingBox3d[segments.Length];
            for (int i = 0; i < segments.Length; i++)
            {
                boxes[i] = BoundingBox3d.Empty.Union(segments[i].Start).Union(segments[i].End);
            }

            return InferenceSpatialIndex.Build(boxes);
        }

        private static InferenceSpatialIndex BuildFaceIndex(InferenceScene scene)
        {
            SnapFace[] faces = scene.FacesArray;
            var boxes = new BoundingBox3d[faces.Length];
            for (int i = 0; i < faces.Length; i++)
            {
                var box = BoundingBox3d.Empty;
                foreach (Vector3d vertex in faces[i].Ring)
                {
                    box = box.Union(vertex);
                }

                boxes[i] = box;
            }

            return InferenceSpatialIndex.Build(boxes);
        }

        /// <summary>
        /// Грань подходит курсору: точка, принадлежащая грани, лежит в пределах
        /// описанной сферы контура, поэтому грань, чья сфера не пересекает конус
        /// толеранса луча, не может дать принимаемого кандидата.
        /// </summary>
        private bool IsProjectedFaceNearCursor(SnapFace face)
            => IsWithinSnapRadius(face.Centroid, face.BoundingRadius);

        private bool TryMeasure(Vector3d point, out double screenDistance)
        {
            screenDistance = 0;
            if (!IsWithinSnapRadius(point))
            {
                return false;
            }

            Vector2d? projected = _viewport.TryProject(point);
            if (projected is null)
            {
                return false;
            }

            screenDistance = Vector2d.Distance(projected.Value, _cursor);
            return screenDistance <= _tolerancePx;
        }

        /// <summary>
        /// Дешёвый предварительный фильтр толеранса в мировых единицах: точка вне
        /// радиуса толеранса вокруг луча курсора не может пройти экранную проверку
        /// (масштаб мир/пиксель одинаков по обеим осям), поэтому отсекается до дорогих
        /// проекций с делениями — иначе каждое событие указателя стоит секунды на
        /// сценах с сотнями тысяч рёбер. <paramref name="extraMargin"/> — запас для
        /// протяжённых объектов (полдлины сегмента, радиус грани).
        /// </summary>
        private bool IsWithinSnapRadius(Vector3d point, double extraMargin = 0)
        {
            double radius;
            if (_viewport.Projection == InferenceProjection.Perspective)
            {
                double depth = _viewport.DepthOf(point);
                if (depth <= 0)
                {
                    return false;
                }

                radius = (_snapRadiusPerDepth * depth) + extraMargin;
            }
            else
            {
                radius = _snapRadiusWorld + extraMargin;
            }

            Vector3d offset = point - _ray.Origin;
            double along = Vector3d.Dot(offset, _rayDirection);
            double perpendicularSquared = offset.LengthSquared() - (along * along);
            if (perpendicularSquared < 0)
            {
                perpendicularSquared = 0;
            }

            return perpendicularSquared <= radius * radius;
        }

        private double Confidence(double screenDistance)
            => InferenceMath.Clamp01(1.0 - screenDistance / _tolerancePx);

        /// <summary>
        /// Мировой радиус толеранса на глубине точки; 0 — точка за камерой
        /// (геометрические совпадения не засчитываются).
        /// </summary>
        private double WorldTolerance(Vector3d reference)
        {
            if (_viewport.Projection == InferenceProjection.Perspective && _viewport.DepthOf(reference) <= 0)
            {
                return 0;
            }

            return _viewport.WorldRadiusAt(reference, _tolerancePx);
        }

        private static void ResolveModifiers(
            SnapModifiers modifiers,
            out bool pointsAllowed,
            out HashSet<SnapType> allowedLinear)
        {
            allowedLinear = [];
            bool anyLock =
                (modifiers & (SnapModifiers.LockAxisX | SnapModifiers.LockAxisY | SnapModifiers.LockAxisZ
                    | SnapModifiers.LockParallel | SnapModifiers.LockPerpendicular | SnapModifiers.LockTangent)) != 0;

            if (anyLock)
            {
                // Режим заморозки направления (стрелки/Shift): только линейные ограничения.
                pointsAllowed = false;
                if ((modifiers & SnapModifiers.LockAxisX) != 0)
                {
                    allowedLinear.Add(SnapType.AxisX);
                }

                if ((modifiers & SnapModifiers.LockAxisY) != 0)
                {
                    allowedLinear.Add(SnapType.AxisY);
                }

                if ((modifiers & SnapModifiers.LockAxisZ) != 0)
                {
                    allowedLinear.Add(SnapType.AxisZ);
                }

                if ((modifiers & SnapModifiers.LockParallel) != 0)
                {
                    allowedLinear.Add(SnapType.Parallel);
                }

                if ((modifiers & SnapModifiers.LockPerpendicular) != 0)
                {
                    allowedLinear.Add(SnapType.Perpendicular);
                }

                if ((modifiers & SnapModifiers.LockTangent) != 0)
                {
                    allowedLinear.Add(SnapType.Tangent);
                }

                return;
            }

            pointsAllowed = true;
            if ((modifiers & SnapModifiers.ParallelPerpendicularOnly) != 0)
            {
                allowedLinear.Add(SnapType.Parallel);
                allowedLinear.Add(SnapType.Perpendicular);
                return;
            }

            if ((modifiers & SnapModifiers.PointsOnly) != 0)
            {
                return;
            }

            allowedLinear.Add(SnapType.AxisX);
            allowedLinear.Add(SnapType.AxisY);
            allowedLinear.Add(SnapType.AxisZ);
            allowedLinear.Add(SnapType.Parallel);
            allowedLinear.Add(SnapType.Perpendicular);
            allowedLinear.Add(SnapType.Tangent);
            allowedLinear.Add(SnapType.AxisInstanceX);
            allowedLinear.Add(SnapType.AxisInstanceY);
            allowedLinear.Add(SnapType.AxisInstanceZ);
            allowedLinear.Add(SnapType.ExtendEdge);
            allowedLinear.Add(SnapType.FromPoint);
            allowedLinear.Add(SnapType.PerpendicularToFace);
            allowedLinear.Add(SnapType.TangentAtVertex);
        }

        /// <summary>
        /// Быстрый отсев пар для пересечений: если AABB сегментов не пересекаются
        /// с запасом допуска, точного пересечения быть не может.
        /// </summary>
        private static bool BoundsOverlap(SnapSegment a, SnapSegment b, double tolerance)
        {
            return Math.Min(a.Start.X, a.End.X) - tolerance <= Math.Max(b.Start.X, b.End.X)
                && Math.Min(b.Start.X, b.End.X) - tolerance <= Math.Max(a.Start.X, a.End.X)
                && Math.Min(a.Start.Y, a.End.Y) - tolerance <= Math.Max(b.Start.Y, b.End.Y)
                && Math.Min(b.Start.Y, b.End.Y) - tolerance <= Math.Max(a.Start.Y, a.End.Y)
                && Math.Min(a.Start.Z, a.End.Z) - tolerance <= Math.Max(b.Start.Z, b.End.Z)
                && Math.Min(b.Start.Z, b.End.Z) - tolerance <= Math.Max(a.Start.Z, a.End.Z);
        }

        /// <summary>
        /// Отсев «ребро × грань» по AABB с запасом допуска: точка пересечения лежит
        /// внутри проекции грани, поэтому разделённые bbox сразу отбрасываются.
        /// </summary>
        private static bool SegmentFaceBoundsOverlap(SnapSegment segment, SnapFace face, double tolerance)
        {
            Vector3d min = face.Ring[0];
            Vector3d max = face.Ring[0];
            for (int i = 1; i < face.Ring.Count; i++)
            {
                Vector3d vertex = face.Ring[i];
                min = new Vector3d(Math.Min(min.X, vertex.X), Math.Min(min.Y, vertex.Y), Math.Min(min.Z, vertex.Z));
                max = new Vector3d(Math.Max(max.X, vertex.X), Math.Max(max.Y, vertex.Y), Math.Max(max.Z, vertex.Z));
            }

            return Math.Min(segment.Start.X, segment.End.X) - tolerance <= max.X
                && Math.Max(segment.Start.X, segment.End.X) + tolerance >= min.X
                && Math.Min(segment.Start.Y, segment.End.Y) - tolerance <= max.Y
                && Math.Max(segment.Start.Y, segment.End.Y) + tolerance >= min.Y
                && Math.Min(segment.Start.Z, segment.End.Z) - tolerance <= max.Z
                && Math.Max(segment.Start.Z, segment.End.Z) + tolerance >= min.Z;
        }

        private static bool SharesEndpoint(SnapSegment a, SnapSegment b)
        {
            const double epsilonSquared = 1e-18;
            return (a.Start - b.Start).LengthSquared() <= epsilonSquared
                || (a.Start - b.End).LengthSquared() <= epsilonSquared
                || (a.End - b.Start).LengthSquared() <= epsilonSquared
                || (a.End - b.End).LengthSquared() <= epsilonSquared;
        }

        private static (long X, long Y, long Z) DirectionKey(Vector3d direction)
        {
            // Знак канонизируется: направление и его противоположное считаются одним.
            Vector3d d = direction.Normalized();
            if (d.X < 0 || (d.X == 0 && d.Y < 0) || (d.X == 0 && d.Y == 0 && d.Z < 0))
            {
                d = -d;
            }

            return Quantize(d);
        }

        private static List<SnapCandidate> Dedupe(List<SnapCandidate> ordered)
        {
            var seen = new HashSet<(SnapType, (long, long, long), (long, long, long), (long, long, long))>();
            var result = new List<SnapCandidate>(ordered.Count);
            foreach (SnapCandidate candidate in ordered)
            {
                var key = (
                    candidate.Type,
                    Quantize(candidate.Point),
                    Quantize(candidate.Direction ?? Vector3d.Zero),
                    Quantize(candidate.SecondaryPoint ?? Vector3d.Zero));
                if (seen.Add(key))
                {
                    result.Add(candidate);
                }
            }

            return result;
        }

        private static (long X, long Y, long Z) Quantize(Vector3d v)
            => ((long)Math.Round(v.X * 1e6), (long)Math.Round(v.Y * 1e6), (long)Math.Round(v.Z * 1e6));
    }
}
