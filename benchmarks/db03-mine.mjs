import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import { basename, join } from "node:path";
import { availableParallelism, arch, platform, release } from "node:os";
import { DatabaseSync } from "node:sqlite";

const inputs = process.argv.slice(2);
if (!inputs.length) throw new Error("usage: node benchmarks/db03-mine.mjs DIRECTORY...");

const hash = value => createHash("sha256").update(value).digest("hex");
const load = (dir, name) => {
  const bytes = readFileSync(join(dir, name));
  return [bytes.toString().trimEnd().split("\n").map(line => JSON.parse(line)), hash(bytes)];
};
const round = value => Math.round(value * 1e6) / 1e6;

function mine(dir, rows, expected) {
  const db = new DatabaseSync(":memory:");
  try {
    db.exec(`
      CREATE TABLE battle(id INTEGER PRIMARY KEY, block TEXT, variant TEXT, seed TEXT, policy TEXT,
                          ap INTEGER, speed INTEGER, horizon INTEGER, outcome TEXT, termination TEXT, won INTEGER);
      CREATE TABLE event(battle INTEGER REFERENCES battle, pos INTEGER, kind TEXT, unit TEXT, skill TEXT,
                         action TEXT, burst INTEGER, lost INTEGER, name TEXT,
                         PRIMARY KEY(battle,pos));
      CREATE TABLE decision(battle INTEGER REFERENCES battle, ordinal INTEGER, source TEXT,
                           ap INTEGER, gauge TEXT, finishCt INTEGER, PRIMARY KEY(battle,ordinal));
      BEGIN;`);
    const insertBattle = db.prepare("INSERT INTO battle VALUES(?,?,?,?,?,?,?,?,?,?,?)");
    const insertDecision = db.prepare("INSERT INTO decision VALUES(?,?,?,?,?,?)");
    const insertEvent = db.prepare("INSERT INTO event VALUES(?,?,?,?,?,?,?,?,?)");
    let eventCount = 0;
    for (const row of rows) {
      insertBattle.run(row.id, row.block, row.variant, row.seed, row.policy, row.initialAp, row.speed,
        row.limit, row.frames.at(-1).outcome.kind, row.frames.at(-1).kind, Number(row.won));
      let pos = 0;
      for (const { events } of row.frames) for (const { kind, data } of events) {
        // Don't join decisionEvents or projection checkpoints back to these counts.
        insertEvent.run(row.id, pos++, kind,
          data?.action?.actorId ?? data?.actorId ?? data?.targetId ?? data?.unitId ?? null,
          data?.action?.skillId ?? null, data?.action?.actionKind ?? null, data?.action?.burstLevel ?? null,
          kind === "damage_resolved" ? data.hpLost : null,
          kind === "turn_acquired" ? data.source : data?.statusId ?? null);
      }
      eventCount += pos;
      let ordinal = 0;
      for (const frame of row.frames) if (frame.kind === "input_required" && frame.decision.actorId === "a") {
        const unit = frame.state.units.find(unit => unit.id === "a");
        insertDecision.run(row.id, ordinal++, frame.decision.turnSource, unit.actionPoints,
          `${unit.gauge.numerator}/${unit.gauge.denominator}`, unit.cooldowns.finish ?? 0);
      }
    }
    db.exec(`
      COMMIT;
      CREATE TEMP TABLE fact AS
        WITH boundary AS (
          SELECT battle,
                 MIN(pos) FILTER (WHERE kind='died') AS death,
                 MIN(pos) FILTER (WHERE kind='skill_used' AND action='Selected' AND unit='b') AS foe,
                 MIN(pos) FILTER (WHERE kind='skill_used' AND action='Selected' AND unit='a' AND skill='finish') AS finish
          FROM event GROUP BY battle
        )
        SELECT b.*, COUNT(*) FILTER(WHERE e.kind='unquantified_attack_hit') AS unknown,
          COALESCE(SUM(e.lost),0) AS modeled,
          CASE WHEN COUNT(*) FILTER(WHERE e.kind='unquantified_attack_hit')=0
            THEN COALESCE(SUM(e.lost),0) END AS total,
          COUNT(*) FILTER(WHERE e.kind='skill_used' AND e.skill='strike') AS strike,
          COUNT(*) FILTER(WHERE e.kind='skill_used' AND e.skill='probe') AS probe,
          COUNT(*) FILTER(WHERE e.kind='skill_used' AND e.skill='finish' AND e.unit='a') AS finishUses,
          COUNT(*) FILTER(WHERE e.kind='skill_used' AND e.skill='prepare' AND e.unit='a' AND e.burst=1) AS prepBursts,
          COUNT(*) FILTER(WHERE e.kind='status_applied' AND e.name='mark') AS marks,
          COUNT(*) FILTER(WHERE e.kind='turn_acquired' AND e.name='Extra') AS extras,
          COUNT(*) FILTER(WHERE e.kind='skill_used' AND e.action<>'Selected') AS reactions,
          COUNT(*) FILTER(WHERE e.kind='action_points_changed' AND e.unit='a') AS apChanges,
          COALESCE(x.death,-1) AS firstDeath,
          GROUP_CONCAT(e.unit,',' ORDER BY e.pos) FILTER(WHERE e.kind='skill_used') AS actionOrder,
          GROUP_CONCAT(e.unit,',' ORDER BY e.pos) FILTER(WHERE e.kind='skill_used' AND e.pos<=x.death) AS prefix,
          CASE WHEN x.foe IS NULL THEN 'unknown'
               WHEN x.finish < x.foe THEN 'yes' ELSE 'no' END AS goal
        FROM battle b LEFT JOIN event e ON e.battle=b.id LEFT JOIN boundary x ON x.battle=b.id
        GROUP BY b.id;`);
    const evidence = db.prepare(`SELECT id,won,modeled,unknown,total,strike,probe,actionOrder as "order",
      firstDeath,prefix as path,outcome,goal FROM fact ORDER BY id`).all()
      .map(({ outcome, goal, ...facts }) => ({ facts: { ...facts, order: facts.order ?? "" }, outcome, goal }));
    assert.equal(evidence.length, expected.length);
    for (let i = 0; i < evidence.length; i++) assert.deepEqual(evidence[i], expected[i], `${dir} battle ${i}`);

    const groups = (select, groupBy) => db.prepare(`
      SELECT ${select},COUNT(*) AS battles,SUM(won) AS wins,
        SUM(goal='yes') AS goalYes,SUM(goal='no') AS goalNo,SUM(goal='unknown') AS goalUnknown,
        SUM(outcome='victory' AND NOT won) AS losses,
        SUM(termination='turn_limit') AS turnLimits,
        SUM(outcome<>'victory' AND termination<>'turn_limit') AS otherOutcomes,
        SUM(unknown>0) AS unquantifiedBattles,COUNT(total) AS knownTotalBattles,
        MIN(total) AS minTotal,ROUND(AVG(total),4) AS avgTotal,MAX(total) AS maxTotal,
        SUM(firstDeath>=0) AS battlesWithDeath,SUM(marks) AS markEvents,SUM(marks>0) AS markBattles,
        SUM(extras) AS extraTurns,SUM(extras>0) AS extraTurnBattles,
        SUM(reactions) AS reactionEvents,SUM(reactions>0) AS reactionBattles,SUM(apChanges>0) AS apChangeBattles
      FROM fact GROUP BY ${groupBy} ORDER BY ${groupBy}`).all();
    const motifs = db.prepare(`
      WITH seq AS (
        SELECT battle, pos, unit||':'||skill AS label,
          LEAD(unit||':'||skill) OVER (PARTITION BY battle ORDER BY pos) AS next
        FROM event WHERE kind='skill_used'
      )
      SELECT label||' → '||next AS motif,COUNT(*) AS occurrences,COUNT(DISTINCT battle) AS battles
      FROM seq WHERE next IS NOT NULL GROUP BY label,next ORDER BY occurrences DESC,motif LIMIT 12`).all();
    const openings = db.prepare(`
      SELECT b.variant,b.policy,b.ap,b.speed,
        COUNT(*) AS observedFirstBlueDecisions,MIN(d.ap) AS minFirstAp,MAX(d.ap) AS maxFirstAp,
        GROUP_CONCAT(DISTINCT d.gauge ORDER BY d.gauge) AS observedFirstGauge,
        SUM(n.source='Extra') AS immediatelyNextBlueWasExtra,
        SUM(n.source='Extra' AND n.finishCt=0) AS extraWithFinishReady
      FROM battle b JOIN decision d ON d.battle=b.id AND d.ordinal=0
      LEFT JOIN decision n ON n.battle=b.id AND n.ordinal=1
      GROUP BY b.variant,b.policy,b.ap,b.speed ORDER BY b.variant,b.policy,b.ap,b.speed`).all();
    const damageHistogram = db.prepare(`
      SELECT variant,policy,CAST(total/20 AS INTEGER)*20 AS minimumHpLost,COUNT(*) AS battles
      FROM fact GROUP BY variant,policy,minimumHpLost ORDER BY variant,policy,minimumHpLost`).all();
    const pairs = db.prepare(`
      SELECT lo.variant,lo.policy,lo.speed,lo.horizon,COUNT(*) AS pairs,
        SUM(lo.won) AS wins199,SUM(hi.won) AS wins200,
        SUM(lo.won=0 AND hi.won=1) AS changedToWin,SUM(lo.won=1 AND hi.won=0) AS changedFromWin,
        SUM(lo.goal='no' AND hi.goal='yes') AS noToYes,
        SUM(lo.goal='yes' AND hi.goal='no') AS yesToNo,
        SUM(lo.goal='unknown' OR hi.goal='unknown') AS unknownPairs,
        SUM(lo.prepBursts>0) AS prep199,SUM(hi.prepBursts>0) AS prep200
      FROM fact lo JOIN fact hi ON hi.variant=lo.variant AND hi.seed=lo.seed AND hi.policy=lo.policy
        AND hi.speed=lo.speed AND hi.horizon=lo.horizon AND lo.ap=199 AND hi.ap=200
      GROUP BY lo.variant,lo.policy,lo.speed,lo.horizon ORDER BY lo.variant,lo.policy,lo.speed,lo.horizon`).all();
    assert.equal(pairs.reduce((sum, row) => sum + row.pairs, 0)*2, rows.length);
    return { dataset: basename(dir), block: rows[0].block, engine: rows[0].engine, battles: rows.length,
      events: eventCount, verifiedRows: evidence.length, groups: groups("variant,policy,ap,speed,horizon","variant,policy,ap,speed,horizon"),
      eventConditioning: groups("variant,NULL AS policy,(finishUses>=2) AS repeated","variant,repeated"),
      motifs, openings, damageHistogram, matchedAp: pairs };
  } finally {
    db.close();
  }
}

const result = { experiment: "db03-synthetic-v1", runtime: { node: process.version, platform: platform(),
  release: release(), arch: arch(), logicalProcessors: availableParallelism() }, datasets: [] };
for (const dir of inputs) {
  const [rows, replayHash] = load(dir, "battles.jsonl");
  const [expected, referenceHash] = load(dir, "expected.jsonl");
  assert(rows.length > 0);
  const start = performance.now();
  result.datasets.push({ ...mine(dir, rows, expected), replayHash, referenceHash,
    miningSeconds: round((performance.now() - start)/1000) });
}
// Compact table rows with line breaks between major sections.
console.log(JSON.stringify(result, null, 2).replace(/\{\n((?: {10,}[^\n]+\n)+) {8,}\}/g,
  match => JSON.stringify(JSON.parse(match))));
