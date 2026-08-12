# PAC–IHM Compatibility Plan

## Current MVP

The current plan has worked. PAC-managed player-clan parties can evaluate IHM settlement pools, physically travel to suitable villages, towns, and castles, and hire genuine IHM troops that satisfy their PAC templates. Recruitment respects party capacity, wages, gold, IHM pricing, and settlement cooldowns.

This produces an interesting consequence during conquest: as the player's kingdom expands across Calradia, mercenaries associated with conquered factions and regions become available even when those mercenaries were not part of the player's initial kingdom. This is flavorful and makes territorial expansion affect access to regional military markets.

## Phase 3: Regional Mercenary Hubs

Phase 3 should introduce mercenary hubs. Static settlements located around the major cultural borders at the beginning of a campaign would act as regional markets representing the nearby factions.

For example, Danustica is close enough to Imperial and Aserai territory that it could advertise both Praetorians and Immortals. A hub's identity should be based on its geographic location and established trade routes, not continuously recalculated from the changing political border. Danustica should remain an Empire–Aserai mercenary market regardless of which kingdom currently owns it.

A custom mercenary settlement near the center of Calradia would also be very cool. It could eventually function as a free city, mercenary enclave, or continental market. This would be a larger undertaking because it would require campaign-map placement, navigation, scenes, ownership rules, menus, localization, save compatibility, and consideration for other map mods. Existing settlements should prove the hub rules before a custom settlement is attempted.

The intended hub model is:

```text
Regional hub identity → available mercenary cultures
Diplomatic access     → whether a party may visit
Hub supply/cooldown   → how many can be purchased
Distance and danger   → strategic cost
Ownership             → discount or access, not additional troop pools
```

Physical travel must remain important. Hubs should determine where mercenary companies can be found; they must not become a mechanism for injecting elite troops directly into party rosters from anywhere on the map.

## Conquest and Snowballing

The current conquest behavior is enjoyable, but it can become snowbally. Conquering more territory grants access to more mercenaries, and these mercenaries are powerful. Approximately forty elite mercenaries can turn the tide of a battle.

The hub system needs to preserve the reward of gaining regional access without allowing territorial expansion to multiply elite supply without limit. Supply should follow geography and commerce rather than the number of castles a kingdom owns.

Possible safeguards include:

- Shared regional stock instead of independent elite supplies at every conquered castle.
- One cooldown per mercenary company or region.
- Small elite batches, potentially two to five troops per purchase.
- Escalating prices for repeated purchases.
- Clan-wide or company-wide hiring cooldowns.
- Availability that recovers gradually over time.
- Multiple PAC parties competing for and consuming the same supply.
- Reputation or relationship requirements for the strongest companies.
- No additional supply merely because a kingdom captures many settlements in the same region.

Ownership should primarily control safe access or provide a discount. It should not automatically create another complete pool of elite mercenaries.

## Nordic Elite Mercenary Line

Another future objective is to create a new Nordic elite mercenary. This should begin with research into legendary and historical Nordic units and then adapt a suitable concept to Bannerlord's setting.

Potential archetypes include:

- **Húskarl:** an elite household retainer and shield-wall anchor.
- **Úlfheðinn:** a wolf-associated shock warrior.
- **Berserkr:** aggressive assault infantry.
- **Jomsviking-inspired veteran:** a disciplined professional mercenary.
- **Varangian-style guard:** a heavily equipped veteran shaped by foreign service.
- **Hersir:** a noble war leader or upper-tier retainer.

Possible troop-line concepts include:

```text
Jomsviking → Wolf-Coat
```

or a more grounded Bannerlord-style line:

```text
Nord Húskarl → Jarl's Oathsworn
```

A Jomsviking-inspired company is especially suitable because its mobile, professional identity fits naturally into the future regional hub system.

## Before Phase 3 Implementation

Before changing code, prepare a design covering:

1. The initial list of hub settlements and the cultures represented by each.
2. Stable geographic identity versus ownership-dependent behavior.
3. Diplomatic and safety requirements for visiting a hub.
4. Regional stock, purchase quantities, prices, and cooldown ownership.
5. How conquered castles interact with hubs without multiplying elite supply.
6. How the Nordic elite line fits into regional availability and balance.

The completed MVP provides the mechanical foundation:

```text
PAC template
    → IHM settlement pool
    → destination selection
    → physical travel
    → arrival validation
    → payment and cooldown
    → genuine troop recruitment
```

Phase 3 should add an availability and balance policy on top of this pipeline rather than rewrite recruitment.
