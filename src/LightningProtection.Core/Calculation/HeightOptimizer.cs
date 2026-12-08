using System;
using System.Linq;
using LightningProtection.Core.Model;

namespace LightningProtection.Core.Calculation
{
    public sealed class OptimizationResult
    {
        public bool Success { get; set; }
        /// <summary>Подобранная полная высота h молниеприёмников без фиксированной высоты, м.</summary>
        public double RodHeight { get; set; }
        public CalculationResult Calculation { get; set; } = null!;
        public string Message { get; set; } = "";
    }

    /// <summary>
    /// Подбор минимальной высоты: все молниеприёмники без фиксированной высоты получают одинаковую
    /// полную высоту h от планировочного нуля. Она перебирается от <see cref="ProtectionProject.MinRodHeight"/>
    /// с шагом <see cref="ProtectionProject.HeightStep"/> до <see cref="ProtectionProject.MaxRodHeight"/>, пока все
    /// объекты не окажутся защищены. Шаги, при которых h не выше отметки установки какого-либо
    /// молниеприёмника (высота молниеотвода получилась бы нулевой или отрицательной), пропускаются.
    /// </summary>
    public static class HeightOptimizer
    {
        /// <summary>Наименьшая высота молниеотвода над отметкой установки, м.</summary>
        private const double MinAboveBase = 1e-3;

        private static string Fmt(double value) => Report.Fmt.N(value, "0.0#");

        public static OptimizationResult Optimize(ProtectionProject project)
        {
            var adjustable = project.Rods.Where(r => !r.IsHeightFixed).ToList();
            if (adjustable.Count == 0)
            {
                var fixedResult = ProtectionCalculator.Calculate(project);
                return new OptimizationResult
                {
                    Success = fixedResult.AllProtected,
                    Calculation = fixedResult,
                    Message = "У всех молниеприёмников высота задана вручную — выполнена только проверка.",
                };
            }

            var original = adjustable.Select(r => r.Height).ToArray();
            var step = project.HeightStep > 0 ? project.HeightStep : 0.5;
            var highestBase = adjustable.Max(r => r.BaseElevation);
            CalculationResult? last = null;
            var tried = 0;

            for (var k = 0; ; k++)
            {
                var h = Math.Round(project.MinRodHeight + k * step, 3);
                if (h > project.MaxRodHeight + 1e-9)
                    break;
                if (h < highestBase + MinAboveBase)
                    continue;

                tried++;
                foreach (var rod in adjustable)
                    rod.Height = h;
                last = ProtectionCalculator.Calculate(project);
                if (!last.AllProtected)
                    continue;

                var message = $"Подобрана высота молниеприёмников h = {Fmt(h)} м от планировочного нуля " +
                              $"(перебор от {Fmt(project.MinRodHeight)} м с шагом {Fmt(step)} м).\n" +
                              "Высота молниеотвода над отметкой установки: " +
                              string.Join(", ", adjustable.Select(r => $"{r.Name} — {Fmt(r.HeightAboveBase)} м")) + ".";
                if (tried == 1)
                    message += "\nОбъекты защищены уже на первом проверенном шаге — меньшую h подбор не проверял. " +
                               (h > project.MinRodHeight + 1e-9
                                   ? $"Меньше нельзя: h должна быть выше отметки установки {Fmt(highestBase)} м."
                                   : "Чтобы найти минимум, уменьшите «h от».");
                return new OptimizationResult
                {
                    Success = true,
                    RodHeight = h,
                    Calculation = last,
                    Message = message,
                };
            }

            for (var i = 0; i < adjustable.Count; i++)
                adjustable[i].Height = original[i];

            return new OptimizationResult
            {
                Success = false,
                Calculation = last ?? ProtectionCalculator.Calculate(project),
                Message = tried == 0
                    ? $"Подбор не выполнен: предел h = {Fmt(project.MaxRodHeight)} м не выше отметки установки {Fmt(highestBase)} м."
                    : $"Не удалось защитить все объекты: h перебрана от {Fmt(project.MinRodHeight)} до {Fmt(project.MaxRodHeight)} м. " +
                      "Высоты возвращены к прежним. Добавьте молниеприёмники или измените их расстановку.",
            };
        }
    }
}
