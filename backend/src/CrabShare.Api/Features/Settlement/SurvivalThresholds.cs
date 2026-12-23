namespace CrabShare.Api.Features.Settlement;

/// <summary>WF3: hằng số của chính sách biểu quyết thanh lý sớm theo tỷ lệ sống.</summary>
public static class SurvivalPolicy
{
    public const int Version = 1;
    public const int VotingHours = 72;

    public const string AutoSurvival = "AutoSurvival";
    public const string Operator = "Operator";
    public const string AutoSurplus = "AutoSurplus";
}

/// <summary>Phép tính thuần, chỉ dùng số nguyên để 28/40 đúng bằng 70%.</summary>
public static class SurvivalThresholds
{
    public static bool Crossed(int alive, int baseCount, int thresholdPct) => 100L * alive <= (long)thresholdPct * baseCount;
}
