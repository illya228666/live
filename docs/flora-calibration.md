# Flora calibration for new worlds

This is a trial profile. It reached the plant-density target in five long
paired runs. Moth persistence and lower plant exhaustion in the late windows
remain unmet.

The opt-in `configs/world-flora-calibration.json` starts a 100 × 100 World Only
map at 0.25 simulated seconds per step. It sows 36 plants at age zero, one per
zone on a 6 × 6 grid. Each starts at 0.8 biomass so both animals can find food
immediately. Founder positions and seed timers are reproducible from the world
seed. Restoring a checkpoint preserves the plants and their timers.

The profile gives each plant a single uptake budget across its home soil cell
and neighboring cell centers within the configured root radius. A root
distributes its claim in proportion to the mineral stock it can reach. Roots
that overlap share each cell's stock in proportion to those claims. The
lower maintenance rate extends survival under stress, and wider seed spacing
limits how many new plants can settle nearby.

## Run a fresh trial world

From the repository root, build Release binaries and prepare the isolated
catalogue once. The existing publication tools use immutable package versions.

```powershell
. ./tools/common.ps1
Initialize-Dotnet
Invoke-Dotnet build tests/ArtificialLife.Tests -c Release
$catalogue = 'artifacts/flora-calibration/catalog'
$version = 'flora-calibration-v1'
./tools/package.ps1 -LogicOnly -Version $version -OutputRoot $catalogue
foreach ($module in 'Garden', 'SeedlingCohorts', 'WaterCycle') {
    ./tools/package-module.ps1 -Description "src/ArtificialLife.Modules.$module/package.json" -PortableVisuals -NoBuild -Version $version -OutputRoot $catalogue
}
./tools/host.ps1 -Action publish -Name flora-calibration-v1 -NoBuild
./tools/world.ps1 run -HostRelease artifacts/hosts/flora-calibration-v1 --mode world-only --config configs/world-flora-calibration.json --directory artifacts/flora-calibration/new-world
```

Use a new world directory for each seed. The world seed can be supplied as
`worldSeed` in a copy of the config.

## Reproduce the comparison

The sampler uses the standard runtime session and records JSON Lines at age
zero and every 100 steps. Run it from the repository root with the same
catalogue as the profile.

```powershell
Invoke-Dotnet build ./tools/measure-flora.cs -c Release -o artifacts/flora-calibration/measure
$sampler = 'artifacts/flora-calibration/measure/measure-flora.dll'
$config = 'configs/world-flora-calibration.json'
Invoke-Dotnet $sampler $config 101 12000 standard
Invoke-Dotnet $sampler $config 101 12000 control
Invoke-Dotnet $sampler $config 101 12000 candidate 0.004 8 6.75
```

The standard run uses the current rules and the current startup. The control
uses the current rules and the same 36 founders as the candidate. Candidate
arguments are plant maintenance per simulated second, root radius, and seed
spacing, respectively. Use `profile` to take all three from the config.

Compare paired runs using the time-weighted average plant count and exhaustion
deaths per plant-second. For each animal species, compare the time-weighted
population, the fraction within reach of eligible food, and the change in
consumed or assimilated plant mass divided by animal-seconds. Moth cargo
transferred back to plants and plant mass held in a boar's nutrient-return
reserve are excluded from the amount eaten.

## Initial calibration

The planned 12 combinations and six tighter follow-ups ran for 12,000 steps
each on seeds 101, 202, and 303. Two profiles passed screening against the
36-founder control. Both then ran for 24,000 steps on seeds 401, 502, 603,
704, and 805, alongside the standard startup and the 36-founder control.

| Plant maintenance / root radius / seed spacing | Fewer plants at 12,000–18,000 | Fewer plants at 18,000–24,000 | Moths at 24,000 |
| --- | ---: | ---: | ---: |
| 0.004 / 8 / 6.75 | 32.3% | 33.6% | 0 in all five worlds |
| 0.00425 / 8 / 7 | 39.2% | 40.1% | 0 in all five worlds |

Plant-density figures are medians of the paired comparisons. With the
0.004 / 8 / 6.75 profile, moths lasted until sampled ages 12,900–15,900.
With the same 36 founders under the original rules, they disappeared at
10,800–12,600. Boars persisted in both profiles and in the control. The
0.004 / 8 / 6.75 profile also exceeded the control's late rate of plant
exhaustion per plant-second. The long-term acceptance criteria therefore
failed even though this profile reached the density target.

Increasing the plant growth rate from 0.018 to 0.027, 0.036, or 0.054 per
simulated second delayed some moth extinctions on seeds 101, 202, and 303.
All nine runs still lost their moths by step 16,300. On seed 101 with growth
0.054, at step 19,200 there were 371 boars and 158 plants with total biomass
50.8. Faster recovery alone did not support both animal populations through
the sustained grazing period.
