namespace Ryzhuk.Assistant.Core.Security.Trust;

/// <summary>The starting table, an exact copy of spec section 7.2. Code, not data: the rules a data dir carries are compared against it (TRUST8).</summary>
internal static class ZoneDefaults
{
    private static readonly FactorSet A = FactorSet.Of(FactorId.A);
    private static readonly FactorSet B = FactorSet.Of(FactorId.B);
    private static readonly FactorSet AB = FactorSet.Of(FactorId.A, FactorId.B);
    private static readonly FactorSet AC = FactorSet.Of(FactorId.A, FactorId.C);

    public static IReadOnlyList<ZoneCell> Cells { get; } = Build();

    public static ZoneRequirement Strongest(Place place) => place switch
    {
        Place.Casa => P(TrustLevel.L3, [AB]),
        Place.Fuori => P(TrustLevel.L2, [AC], notify: true),
        _ => Tel(notify: true),
    };

    private static ZoneRequirement Open() => new(RequirementKind.None, TrustLevel.L0, [], false, false, DelayRule.None);

    private static ZoneRequirement Tel(bool sign = false, bool notify = false, DelayRule delay = DelayRule.None) =>
        new(RequirementKind.PhoneApproval, TrustLevel.L0, [], sign, notify, delay);

    private static ZoneRequirement P(TrustLevel min, FactorSet[] sets, bool sign = false, bool notify = false, DelayRule delay = DelayRule.None) =>
        new(RequirementKind.Proof, min, sets, sign, notify, delay);

    private static ZoneRequirement Exempt(ScopeExemption exemption, ZoneRequirement outside) => Open() with { Exemption = exemption, OutsideScope = outside };

    private static List<ZoneCell> Build()
    {
        var cells = new List<ZoneCell>();
        void Add(string zone, Place place, ZoneOperation op, ZoneRequirement req) => cells.Add(new ZoneCell(zone, place, op, req));

        foreach (var place in new[] { Place.Casa, Place.Fuori, Place.Sconosciuto })
        {
            var unknown = place == Place.Sconosciuto;
            Add(ZoneIds.Chat, place, ZoneOperation.Read, Open());
            Add(ZoneIds.Chat, place, ZoneOperation.Write, unknown ? Tel() : Open());

            foreach (var zone in new[] { ZoneIds.Memory, ZoneIds.Jobs })
            {
                foreach (var op in new[] { ZoneOperation.Read, ZoneOperation.Write })
                {
                    Add(zone, place, op, place switch { Place.Casa => P(TrustLevel.L2, [A, B]), Place.Fuori => P(TrustLevel.L2, [A]), _ => Tel() });
                }
            }

            var bindingCell = place switch
            {
                Place.Casa => P(TrustLevel.L3, [AB]),
                Place.Fuori => P(TrustLevel.L2, [AC], notify: true, delay: DelayRule.OneHour),
                _ => Tel(notify: true, delay: DelayRule.TwentyFourHours),
            };
            var revealCell = place switch
            {
                Place.Casa => P(TrustLevel.L3, [AB], sign: true),
                Place.Fuori => P(TrustLevel.L2, [AC], sign: true, notify: true),
                _ => Tel(sign: true, notify: true),
            };

            Add(ZoneIds.Accounts, place, ZoneOperation.Use, unknown ? Tel() : Exempt(ScopeExemption.InsideBinding, bindingCell));
            Add(ZoneIds.Accounts, place, ZoneOperation.CreateBinding, bindingCell);
            Add(ZoneIds.Accounts, place, ZoneOperation.Reveal, revealCell);
            Add(ZoneIds.Cards, place, ZoneOperation.Pay, unknown ? Tel(sign: true, notify: true) : Exempt(ScopeExemption.InsideMandate, P(TrustLevel.L2, [A], sign: true)));
            Add(ZoneIds.Cards, place, ZoneOperation.CreateOrWidenMandate, bindingCell);
            Add(ZoneIds.Cards, place, ZoneOperation.Reveal, revealCell);

            Add(ZoneIds.Rules, place, ZoneOperation.Tighten, place switch { Place.Casa => P(TrustLevel.L2, [A, B]), Place.Fuori => P(TrustLevel.L2, [A]), _ => Tel() });
            Add(ZoneIds.Rules, place, ZoneOperation.Loosen, place switch
            {
                Place.Casa => P(TrustLevel.L3, [AB], sign: true, delay: DelayRule.Standard),
                Place.Fuori => P(TrustLevel.L2, [AC], sign: true, notify: true, delay: DelayRule.TwentyFourHours),
                _ => Tel(sign: true, notify: true, delay: DelayRule.TwentyFourHours),
            });
        }

        return cells;
    }
}
