# Commands for E10 to E16

This file gives the command and the analysis script for each experiment that `run_experiments.py` does not include.
Do all commands from the root folder of the repository. Each run is deterministic, thus the same command always gives the same results.

## E10

```
python experiments/scripts/run_batch.py experiments/configs/full.json --out results/final/E10_predator_viability --seeds 1-30 --set logging.interval=50 --set diet.enabled=true --set genes.diet.initial=0.5 --sweep "aggression.ambushHits=0,10,30" --sweep "aggression.killEnergyMultiplier=2,5" --sweep "food.spawnRate=3,1.5" --sweep "diet.shape=1,2"
python analysis/viability.py results/final/E10_predator_viability
```

## E10b

```
python experiments/scripts/run_batch.py experiments/configs/full.json --out results/final/E10b_carnivore_skill --seeds 1-30 --set logging.interval=50 --set diet.enabled=true --set genes.diet.initial=0.5 --set aggression.killEnergyMultiplier=5 --set food.spawnRate=3 --set diet.shape=1 --sweep "diet.huntingBonus=0,1,3" --sweep "aggression.oneShotSizeRatio=0,1.5" --sweep "aggression.ambushHits=0,30"
python analysis/viability.py results/final/E10b_carnivore_skill
```

## E10c

```
python experiments/scripts/run_batch.py experiments/configs/full.json --out results/final/E10c_carnivore_conserving --seeds 1-30 --set logging.interval=50 --set diet.enabled=true --set genes.diet.initial=0.5 --set aggression.killValue=Prey --set aggression.killEnergyMultiplier=1 --set food.spawnRate=3 --set diet.shape=1 --sweep "diet.huntingBonus=0,1,3" --sweep "aggression.oneShotSizeRatio=0,1.5" --sweep "aggression.ambushHits=0,30"
python analysis/viability.py results/final/E10c_carnivore_conserving
```

## E11

```
python experiments/scripts/run_batch.py experiments/configs/full.json --out results/final/E11_owner_advantage --seeds 1-30 --contest-log --set logging.interval=50 --set aggression.enabled=false --set size.enabled=false --sweep "contest.physical.ownerDamageFactor=0.67,1,1.1,1.25,1.5,2,3"
python analysis/attrition.py results/final/E11_owner_advantage
```

## E12

```
python experiments/scripts/run_batch.py experiments/configs/walls.json --out results/final/E12_walls --seeds 1-30 --contest-log --set logging.interval=50 --variant "none:walls.enabled=false" --variant "sealed:walls.gaps=0" --variant "gap1:walls.gaps=1" --variant "gap2:walls.gaps=2"
python analysis/walls.py results/final/E12_walls
```

## E12, gap width

```
python experiments/scripts/run_batch.py experiments/configs/walls.json --out results/final/E12_walls_gapwidth --seeds 1-30 --contest-log --set logging.interval=50 --sweep "walls.gaps=0,1" --sweep "walls.gapWidth=50,200"
python analysis/walls.py results/final/E12_walls_gapwidth
```

## E13

```
python experiments/scripts/run_batch.py experiments/configs/realistic.json --out results/final/E13_realistic --seeds 301-330 --set logging.interval=50 --variant "base:" --variant "long:ticks=40000" --variant "grazers_only:founders.fraction=0" --variant "generalists:founders.fraction=0,genes.diet.initial=0.5" --variant "generalists_linear:founders.fraction=0,genes.diet.initial=0.5,diet.shape=1" --variant "no_skill:diet.huntingBonus=0" --variant "ambush:aggression.ambushHits=30" --variant "meat_80pct:aggression.killEnergyMultiplier=0.8" --variant "rich_plants:food.value=20,food.spawnRate=9,food.initialFood=800,food.depletion.capacity=600,eating.plantTicksPerEnergy=0,eating.digestTicks=10" --variant "cheap_bodies:reproduction.cost=10" --variant "no_rest:eating.restWhileDigesting=false" --variant "eat_anything:diet.minEfficiency=0"
python analysis/realistic.py results/final/E13_realistic
```

## E13b

```
python experiments/scripts/run_batch.py experiments/configs/realistic.json --out results/final/E13b_persist_emerge --seeds 401-430 --set logging.interval=50 --variant "rich_long:food.value=20,food.spawnRate=9,food.initialFood=800,food.depletion.capacity=600,eating.plantTicksPerEnergy=0,eating.digestTicks=10,ticks=40000" --variant "eat_anything_long:diet.minEfficiency=0,ticks=40000" --variant "rich_generalists:food.value=20,food.spawnRate=9,food.initialFood=800,food.depletion.capacity=600,eating.plantTicksPerEnergy=0,eating.digestTicks=10,founders.fraction=0,genes.diet.initial=0.5,diet.shape=1" --variant "rich_generalists_ambush:food.value=20,food.spawnRate=9,food.initialFood=800,food.depletion.capacity=600,eating.plantTicksPerEnergy=0,eating.digestTicks=10,founders.fraction=0,genes.diet.initial=0.5,diet.shape=1,aggression.ambushHits=30" --variant "pilot_rules_generalists:food.value=20,food.spawnRate=9,food.initialFood=800,food.depletion.capacity=600,eating.plantTicksPerEnergy=0,eating.digestTicks=10,founders.fraction=0,genes.diet.initial=0.5,diet.shape=1,aggression.ambushHits=30,eating.meatTicksPerEnergy=0,eating.restWhileDigesting=false,reproduction.cost=10,diet.minEfficiency=0"
python analysis/realistic.py results/final/E13b_persist_emerge
```

## E14

```
python experiments/scripts/run_batch.py experiments/configs/islands.json --out results/final/E14_islands --seeds 601-630 --set logging.interval=50 --variant "patches:food.islands.enabled=false,food.depletion.enabled=true,logging.patchRadius=100" --variant "large_near:food.islands.grid=2,food.islands.radius=350,logging.patchRadius=350" --variant "large_far:food.islands.grid=2,food.islands.radius=200,logging.patchRadius=200" --variant "small_near:food.islands.grid=4,food.islands.radius=175,logging.patchRadius=175" --variant "small_far:food.islands.grid=4,food.islands.radius=100,logging.patchRadius=100"
python analysis/islands.py results/final/E14_islands
```

## E15

For the game map, use these commands after `egta.py`: `python experiments/scripts/summarize_batch.py results/final/E15_abundance` and `python analysis/gamemap.py results/final/E15_abundance --rows variant`.

```
python experiments/scripts/run_batch.py experiments/configs/full.json --out results/final/E15_abundance --seeds 1-30 --contest-log --set logging.interval=50 --set food.spawnRate=4.5 --set organism.maxEnergyFactor=1.5 --set organism.backgroundMortality=0.002 --sweep "food.patchCount=0,8" --variant "cap4000:" --variant "cap120:organism.maxPopulation=120,organism.initialPopulation=120" --variant "cap60:organism.maxPopulation=60,organism.initialPopulation=60" --variant "cap30:organism.maxPopulation=30,organism.initialPopulation=30"
python analysis/egta.py results/final/E15_abundance
```

## E16

```
python experiments/scripts/run_batch.py experiments/configs/realistic.json --out results/final/E16_carrying_capacity --seeds 501-530 --set logging.interval=50 --variant "grass_1x:food.spawnRate=15" --variant "grass_2x:food.spawnRate=30" --variant "grass_3x:food.spawnRate=45" --variant "grass_5x:food.spawnRate=75" --variant "big_1x:food.value=20,food.spawnRate=3,food.initialFood=800,food.depletion.capacity=600,eating.plantTicksPerEnergy=0,eating.digestTicks=10" --variant "big_3x:food.value=20,food.spawnRate=9,food.initialFood=800,food.depletion.capacity=600,eating.plantTicksPerEnergy=0,eating.digestTicks=10" --variant "big_5x:food.value=20,food.spawnRate=15,food.initialFood=800,food.depletion.capacity=600,eating.plantTicksPerEnergy=0,eating.digestTicks=10"
python analysis/capacity.py results/final/E16_carrying_capacity
```
