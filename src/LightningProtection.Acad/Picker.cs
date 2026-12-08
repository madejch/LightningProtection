using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using LightningProtection.Core.Model;

namespace LightningProtection.Acad
{
    /// <summary>
    /// Указание объектов и точек на чертеже. Координаты переводятся в метры МСК; объекты
    /// и молниеприёмники добавляются в выбранный расчётный участок.
    /// </summary>
    internal sealed class Picker
    {
        private readonly Editor _ed;
        private readonly Database _db;
        private readonly ProtectionProject _project;
        private readonly ProtectionSystem _system;

        public Picker(Editor ed, Database db, ProtectionProject project, ProtectionSystem system)
        {
            _ed = ed;
            _db = db;
            _project = project;
            _system = system;
        }

        /// <summary>Номер следующего молниеприёмника — сквозной по всем участкам чертежа.</summary>
        private int NextRodNumber => _project.Systems.Sum(s => s.Rods.Count) + 1;

        private double Upm => _project.Drawing.UnitsPerMeter;

        public void AddBuilding()
        {
            var options = new PromptEntityOptions("\nВыберите замкнутую полилинию контура здания: ");
            options.SetRejectMessage("\nНужна полилиния.");
            options.AddAllowedClass(typeof(Polyline), true);
            var selection = _ed.GetEntity(options);
            if (selection.Status != PromptStatus.OK)
                return;

            List<Point2> contour;
            using (var tr = _db.TransactionManager.StartTransaction())
            {
                var polyline = (Polyline)tr.GetObject(selection.ObjectId, OpenMode.ForRead);
                contour = ReadContour(polyline);
                tr.Commit();
            }
            if (contour.Count < 3)
            {
                _ed.WriteMessage("\nУ контура меньше трёх вершин.");
                return;
            }

            var name = AskString("Наименование здания", $"Здание {_project.Systems.Sum(s => s.Objects.Count(o => o.Kind == ObjectKind.Building)) + 1}");
            if (name == null)
                return;
            var top = AskDouble("Отметка верха здания (кровля, парапет), м", 10);
            if (top == null)
                return;

            var building = ObjectPresets.Building(name, top.Value);
            building.Contour = contour;
            _system.Objects.Add(building);
        }

        public void AddGasVent()
        {
            var axis = AskPoint("\nУкажите ось продувочной свечи: ");
            if (axis == null)
                return;
            var name = AskString("Наименование", "Продувочная свеча ГРУ");
            if (name == null)
                return;
            var outlet = AskDouble("Отметка обреза свечи, м", 6);
            if (outlet == null)
                return;
            _system.Objects.Add(ObjectPresets.GasVent(name, axis, outlet.Value));
        }

        public void AddBreathingValve()
        {
            var axis = AskPoint("\nУкажите ось дыхательного клапана: ");
            if (axis == null)
                return;
            var name = AskString("Наименование", "Дыхательный клапан резервуара ДТ");
            if (name == null)
                return;
            var valve = AskDouble("Отметка дыхательного клапана, м", 4);
            if (valve == null)
                return;
            _system.Objects.Add(ObjectPresets.BreathingValve(name, axis, valve.Value));
        }

        public void AddRods()
        {
            var baseElevation = AskDouble("Отметка установки молниеприёмников (0 — земля), м", 0);
            if (baseElevation == null)
                return;
            while (true)
            {
                var point = AskPoint($"\nУкажите место молниеприёмника Мл{NextRodNumber} ({_system.Name}) или Enter для завершения: ");
                if (point == null)
                    return;
                _system.Rods.Add(new LightningRod
                {
                    Name = $"Мл{NextRodNumber}",
                    X = point.X,
                    Y = point.Y,
                    BaseElevation = baseElevation.Value,
                    Height = baseElevation.Value + 10,
                });
            }
        }

        /// <summary>Новое место молниеприёмника; высота, отметка установки и обозначение сохраняются.</summary>
        public void Relocate(LightningRod rod)
        {
            var point = AskPointFrom($"\nНовое место {rod.Name}: ", new Point2(rod.X, rod.Y));
            if (point == null)
                return;
            rod.X = point.X;
            rod.Y = point.Y;
        }

        /// <summary>
        /// Новое место объекта. Свеча и клапан — новая ось. Здание — новая полилиния контура
        /// или смещение двумя точками (ключ «Сместить»). Отметки и параметры защиты сохраняются.
        /// </summary>
        public void Relocate(ProtectedObject obj)
        {
            if (obj.IsCircular)
            {
                var point = AskPointFrom($"\nНовая ось «{obj.Name}»: ", obj.Center);
                if (point != null)
                    obj.Center = point;
                return;
            }

            var options = new PromptEntityOptions($"\nВыберите новую полилинию контура «{obj.Name}» или ");
            options.SetRejectMessage("\nНужна полилиния.");
            options.AddAllowedClass(typeof(Polyline), true);
            options.Keywords.Add("Displace", "Сместить", "Сместить");
            options.AppendKeywordsToMessage = true;
            var selection = _ed.GetEntity(options);
            if (selection.Status == PromptStatus.Keyword)
            {
                var from = AskPoint("\nБазовая точка смещения: ");
                if (from == null)
                    return;
                var to = AskPointFrom("\nВторая точка смещения: ", from);
                if (to == null)
                    return;
                obj.Contour = obj.Contour.Select(p => new Point2(p.X + to.X - from.X, p.Y + to.Y - from.Y)).ToList();
                return;
            }
            if (selection.Status != PromptStatus.OK)
                return;

            List<Point2> contour;
            using (var tr = _db.TransactionManager.StartTransaction())
            {
                contour = ReadContour((Polyline)tr.GetObject(selection.ObjectId, OpenMode.ForRead));
                tr.Commit();
            }
            if (contour.Count < 3)
            {
                _ed.WriteMessage("\nУ контура меньше трёх вершин.");
                return;
            }
            obj.Contour = contour;
        }

        /// <summary>Точка в метрах с «резиновой нитью» от прежнего положения (тоже в метрах).</summary>
        private Point2? AskPointFrom(string message, Point2 from)
        {
            var wcsToUcs = _ed.CurrentUserCoordinateSystem.Inverse();
            var options = new PromptPointOptions(message)
            {
                AllowNone = true,
                UseBasePoint = true,
                UseDashedLine = true,
                BasePoint = new Point3d(from.X * Upm, from.Y * Upm, 0).TransformBy(wcsToUcs),
            };
            var result = _ed.GetPoint(options);
            if (result.Status != PromptStatus.OK)
                return null;
            var wcs = result.Value.TransformBy(_ed.CurrentUserCoordinateSystem);
            return new Point2(wcs.X / Upm, wcs.Y / Upm);
        }

        /// <summary>Точка в единицах чертежа (МСК) для размещения вида, таблиц и текста.</summary>
        public Point2? AskPlacement(string message)
        {
            var result = _ed.GetPoint(new PromptPointOptions("\n" + message) { AllowNone = true });
            if (result.Status != PromptStatus.OK)
                return null;
            var wcs = result.Value.TransformBy(_ed.CurrentUserCoordinateSystem);
            return new Point2(wcs.X, wcs.Y);
        }

        private Point2? AskPoint(string message)
        {
            var placement = AskPlacement(message.TrimStart('\n'));
            return placement == null ? null : new Point2(placement.X / Upm, placement.Y / Upm);
        }

        private string? AskString(string message, string defaultValue)
        {
            var result = _ed.GetString(new PromptStringOptions($"\n{message} <{defaultValue}>: ") { AllowSpaces = true });
            if (result.Status != PromptStatus.OK)
                return null;
            return string.IsNullOrWhiteSpace(result.StringResult) ? defaultValue : result.StringResult.Trim();
        }

        private double? AskDouble(string message, double defaultValue)
        {
            var options = new PromptDoubleOptions($"\n{message}")
            {
                DefaultValue = defaultValue,
                UseDefaultValue = true,
                AllowNegative = true,
            };
            var result = _ed.GetDouble(options);
            return result.Status == PromptStatus.OK ? result.Value : (double?)null;
        }

        /// <summary>Вершины полилинии в метрах; дуговые сегменты разбиваются на хорды.</summary>
        private List<Point2> ReadContour(Polyline polyline)
        {
            const int arcDivisions = 8;
            var points = new List<Point2>();
            var segments = polyline.Closed ? polyline.NumberOfVertices : polyline.NumberOfVertices - 1;

            for (var i = 0; i < polyline.NumberOfVertices; i++)
            {
                Add(polyline.GetPoint3dAt(i));
                if (i < segments && System.Math.Abs(polyline.GetBulgeAt(i)) > 1e-9)
                    for (var k = 1; k < arcDivisions; k++)
                        Add(polyline.GetPointAtParameter(i + (double)k / arcDivisions));
            }
            return points;

            void Add(Point3d p) => points.Add(new Point2(p.X / Upm, p.Y / Upm));
        }
    }
}
