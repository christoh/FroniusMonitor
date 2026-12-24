namespace De.Hochstaetter.Fronius.Models.Gen24.Settings;

/// <summary>
/// Everything an inverter keeps at <c>api/config/timeofuse</c>: the rules, and since firmware 1.43.7-1
/// (config API 12) the switch that says how strictly it holds the battery to them.
/// </summary>
/// <remarks>
/// The two are written together or not at all, see <see cref="GetToken"/>, which is why they are one type.
/// </remarks>
public class Gen24TimeOfUseSettings
{
    public IReadOnlyList<Gen24ChargingRule> Rules { get; init; } = [];

    /// <summary>
    /// <c>softTimeOfUse</c>. On, the battery may be charged with more than a rule for the maximum charging power
    /// allows as long as the inverter would otherwise have to reduce its power, because of the export limit for
    /// instance. Off, which is how the inverter comes, the rule always applies and the power is lost.
    /// </summary>
    /// <remarks>
    /// <see langword="null"/> as read from an inverter means that its firmware does not know the switch. In
    /// settings that are to be written it means that nobody asked for a change, and the inverter keeps what it has.
    /// </remarks>
    public bool? AllowChargingDuringDerating { get; init; }

    /// <param name="token">The <c>timeofuse</c> group of the config.</param>
    [SuppressMessage("ReSharper", "StringLiteralTypo")]
    public static Gen24TimeOfUseSettings Parse(JsonNode? token) => new()
    {
        Rules = Gen24ChargingRule.ParseList(token),
        AllowChargingDuringDerating = token?["softTimeOfUse"].AsBoolean(),
    };

    /// <summary>
    /// What has to go to <c>api/config/timeofuse</c> to turn <paramref name="current"/> into this, and an empty
    /// object where the two say the same thing.
    /// </summary>
    /// <remarks>
    /// Not a delta, unlike the other groups: the inverter takes the whole list of rules or nothing. The switch
    /// always goes with the rules and the rules always go with the switch, because that is what the inverter's own
    /// web interface sends, whichever of the two the user changed. An inverter that does not report the switch is
    /// never sent it.
    /// </remarks>
    public JsonObject GetToken(Gen24TimeOfUseSettings current)
    {
        var allowChargingDuringDerating = current.AllowChargingDuringDerating is null
            ? null
            : AllowChargingDuringDerating ?? current.AllowChargingDuringDerating;

        if (Rules.SequenceEqual(current.Rules) && allowChargingDuringDerating == current.AllowChargingDuringDerating)
        {
            return new JsonObject();
        }

        var token = Gen24ChargingRule.GetToken(Rules);

        if (allowChargingDuringDerating is { } isAllowed)
        {
            token.Add("softTimeOfUse", isAllowed);
        }

        return token;
    }
}
