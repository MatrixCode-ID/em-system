namespace Em.Ui.Wpf.Shared
{
   /// <summary>
   /// Settings of the user-controlled UI scale, passed to the callback of
   /// <see cref="EmAppBuilder.UseUiScale(Action{UiScaleOptions}?)"/>.
   /// </summary>
   /// <remarks>
   /// The UI scale is a display zoom chosen by the user, not a density: the shared Material styles keep their
   /// own sizes and the whole window is magnified or reduced as one picture.
   /// </remarks>
   public sealed class UiScaleOptions
   {
      /// <summary>The smallest step a host may offer, in percent.</summary>
      public const int MinPercent = 50;

      /// <summary>The largest step a host may offer, in percent.</summary>
      public const int MaxPercent = 200;

      /// <summary>The steps offered when the host gives none: 70, 80, 90, 100, 110, 120, 130 and 150 percent.</summary>
      public static IReadOnlyList<int> DefaultSteps { get; } = [70, 80, 90, 100, 110, 120, 130, 150];

      /// <summary>
      /// The steps the user can choose from, in percent. Each value must lie between <see cref="MinPercent"/>
      /// and <see cref="MaxPercent"/>, appear once, and 100 must be one of them. The order does not matter:
      /// the steps are sorted ascending when the application is built.
      /// </summary>
      public IList<int> Steps { get; set; } = [.. DefaultSteps];

      // Checked once while BuildApp runs, so a wrong list stops the application before any window appears
      // rather than leaving a menu the user cannot get back to 100% from.
      internal IReadOnlyList<int> ValidateSteps() {
         if (Steps is null || Steps.Count == 0)
            throw new InvalidOperationException("UiScaleOptions.Steps must contain at least the 100% step.");
         foreach (var step in Steps) {
            if (step is < MinPercent or > MaxPercent)
               throw new InvalidOperationException(
                  $"UiScaleOptions.Steps contains {step}%, outside the allowed range {MinPercent}-{MaxPercent}%.");
         }
         var duplicate = Steps.GroupBy(s => s).FirstOrDefault(g => g.Count() > 1);
         if (duplicate is not null)
            throw new InvalidOperationException($"UiScaleOptions.Steps contains {duplicate.Key}% more than once.");
         if (!Steps.Contains(100))
            throw new InvalidOperationException("UiScaleOptions.Steps must contain the 100% step.");
         return [.. Steps.Order()];
      }
   }
}
