import { z } from 'zod';
import dslLimits from '../../../contracts/dsl-limits.json';
import importLimits from '../../../contracts/import-limits.json';
import { breakthroughSchema, equipmentRanksSchema, growthLimits, importProgressSchema, specEvidence, specPreviewResult } from './specPreview';

export const outerplaneImportLimits = importLimits;
export const importVersionSchema = z.object({ schema: z.int(), resource: z.string(), hash: z.string() });
const importDiagnostic = z.object({ code: z.string(), impact: z.string() });
export { importProgressSchema } from './specPreview';
export const importGearSchema = z.object({ definitionId: z.int(), slot: z.string().nullable(), name: z.string().nullable(),
    enhancement: z.int().nullable(), breakthrough: z.int().nullable(), singularity: z.int().nullable() });
export { equipmentRanksSchema } from './specPreview';
const ownedCharacter = z.object({
    position: z.int(), definitionId: z.int(), effectiveDefinitionId: z.int(), fusionDefinitionId: z.int().nullable(),
    name: z.string().nullable(), variant: z.string().nullable(), contentId: z.string().nullable(), evidence: z.string(),
    stats: z.record(z.string(), z.string()).nullable(), displayStats: z.record(z.string(), z.string()).optional(),
    progress: importProgressSchema.nullable(),
    displayPower: z.object({ value: z.int().nonnegative(), complete: z.boolean(), model: z.string(),
        omissions: z.array(z.string()), affinityHypotheses: z.array(z.object({
            stat: z.enum(['ST_ATK', 'ST_DEF', 'ST_HP']), amount: z.int().positive(), value: z.int().nonnegative()
        })).optional() }).optional(),
    skillLevels: z.array(z.int().nullable()), levels: z.record(z.string(), z.int()), equipment: z.array(z.string()),
    equipmentRanks: equipmentRanksSchema.optional(), sharedEquipment: z.array(z.string()).optional(),
    gear: z.array(importGearSchema), complete: z.boolean(), diagnostics: z.array(importDiagnostic),
    assumptions: z.array(z.string()), unsupported: z.array(z.string())
});
const inventoryId = z.string().regex(/^\d+$/);
const importedInventory = z.object({
    characters: z.array(z.object({ position: z.int().positive(), characterId: inventoryId })),
    items: z.array(z.object({
        itemId: inventoryId, definitionId: z.int(), equippedTo: inventoryId.nullable(),
        slot: z.string().nullable(), set: z.string().nullable(), stars: z.int().nullable(),
        enhancement: z.int().nullable(), breakthrough: z.int().nullable(), singularity: z.int().nullable(),
        mainOptions: z.array(z.int()).nullable(), subOptions: z.array(z.object({
            id: z.int(), level: z.int().nullable(), baseLevel: z.int().nullable()
        })).nullable(),
        growthLimits: growthLimits.optional()
    }))
});
const outerplaneImport = z.object({ kind: z.literal('outerplane_import'), version: importVersionSchema,
    characters: z.array(ownedCharacter), diagnostics: z.array(importDiagnostic), inventory: importedInventory.optional(),
    specPreview: specPreviewResult.optional() });
export type OuterplaneImport = z.infer<typeof outerplaneImport>;
export type OwnedCharacter = z.infer<typeof ownedCharacter>;
export type ImportRequest = { op: 'import_outerplane'; files: Document[]; includeInventory?: boolean; displayPowerAffinityAt?: number;
    version: z.infer<typeof importVersionSchema>; overrides?: { position: number; level: number }[] };

const decimal = z.string().regex(/^-?\d+$/);
const natural = z.string().regex(/^\d+$/);
export const rationalSchema = z.object({ numerator: decimal, denominator: z.string().regex(/^[1-9]\d*$/) });
export const documentSchema = z.object({ file: z.string().min(1), source: z.string() });
export const maxDslDocuments = dslLimits.maxDocuments;
export const documentListSchema = z.array(documentSchema).min(1).max(maxDslDocuments);
const handle = z.string().min(1);
const integers = z.record(z.string(), z.int());
const stats = z.record(z.string(), rationalSchema);
const locationSchema = z.object({ file: z.string(), line: natural, column: natural });
export const durationSchema = z.object({
    kind: z.enum(['owner_turn_start', 'owner_turn_end', 'until_event', 'permanent']),
    event: z.enum(['HolderDied', 'SourceDied', 'HolderRevived', 'ChainEnded']).nullable(),
    tick: z.enum(['TickOnBoundary', 'SkipHolderGrantTurn'])
});
const unitDefinition = z.object({
    growthRange: z.tuple([z.int(), z.int()]).nullish(),
    id: z.string(), location: locationSchema, defaults: z.object({
        speed: z.string(), maxHp: z.int(), attack: z.int(), defense: z.int(),
        effectiveness: rationalSchema.optional(), resilience: rationalSchema.optional(),
        criticalRate: rationalSchema.optional(), criticalDamage: rationalSchema.optional(), penetration: rationalSchema.optional(),
        damageIncrease: rationalSchema.optional(), damageReduction: rationalSchema.optional(), criticalDamageReduction: rationalSchema.optional(),
        finalDamageIncrease: rationalSchema.optional(), finalDamageReduction: rationalSchema.optional()
    }).nullable(),
    skills: z.array(z.object({ id: z.string(), cooldown: z.int(), maxLevel: z.int(),
        policy: z.enum(['none', 'unrestricted', 'select', 'conditional']), count: z.int().nullable() })),
    unlocks: z.array(z.object({ kind: z.enum(['growth', 'equipment']), value: z.string(), skillId: z.string() }))
});
const catalog = z.object({ kind: z.literal('catalog'), units: z.array(unitDefinition),
    equipment: z.array(z.object({ id: z.string(), displayName: z.string().nullable(), location: locationSchema })).default([]),
    rules: z.array(z.object({ id: z.string(), location: locationSchema })).default([]),
    chainOpeners: z.array(z.object({ id: z.string(), cpCost: z.int().nonnegative(), memberCount: z.int().positive(),
        memberSkill: z.string(), requiresAction: z.boolean(), normalTurnOnly: z.boolean(), location: locationSchema })).optional(),
    statuses: z.array(z.object({ id: z.string(), location: locationSchema, duration: durationSchema })),
    documents: z.array(documentSchema) });
const gauges = z.array(z.object({ id: z.string(), gauge: rationalSchema }));
const analysis = z.object({
    kind: z.literal('turn_analysis'),
    turns: z.array(z.object({ number: natural, actorId: z.string(), time: rationalSchema, elapsed: rationalSchema, before: gauges, after: gauges })),
    participants: z.array(z.object({ id: z.string(), team: z.string(), actions: z.int(), nextIn: rationalSchema, gauge: rationalSchema }))
});
export type Catalog = z.infer<typeof catalog>;
export type TurnAnalysis = z.infer<typeof analysis>;
export type TurnParticipant = { id: string; team: string; speed: string; gauge: string };
const stageTurnLimit = z.object({
    turns: z.int().positive(), count: z.literal('settled_turns'), objective: z.literal('defeat_enemies'),
    team: z.string(), evidence: z.string().min(1)
});
const stageResult = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('success') }),
    z.object({ kind: z.literal('failure'), reason: z.enum(['defeated', 'draw', 'turn_limit']) })
]);
export const stateSchema = z.object({
    units: z.array(z.object({
        id: z.string(), definitionId: z.string(), team: z.string(), hp: z.int(), maxHp: z.int().positive(),
        battleType: z.string().nullable().optional(),
        isDead: z.boolean(), deathCount: natural.optional(), form: z.string().optional(), revivalProhibited: z.boolean().optional(), gauge: rationalSchema, turnsConsumed: natural, baseStats: stats, effectiveStats: stats,
        element: z.string(), cooldowns: integers, actionPoints: z.int().nonnegative().default(0),
        maxActionPoints: z.int().nonnegative().optional(),
        weaknessGauge: z.object({ current: z.int().nonnegative(), maximum: z.int().positive() }).optional(),
        isBreakActive: z.boolean().optional(),
        rage: z.object({ active: z.boolean(), hasEntered: z.boolean(), belowThreshold: z.boolean(),
            expiresAtOwnTurn: natural.nullable() }).optional(),
        statuses: z.array(z.object({
            id: z.string(), instanceId: natural, sourceId: z.string(), holderId: z.string(), duration: durationSchema.optional(),
            value: rationalSchema, stacks: z.int(), remainingTurns: z.int().nullable(), activeModifierIndices: z.array(z.int())
        }))
    })),
    turnsConsumed: natural, time: rationalSchema, nextStatusId: natural, drawCount: natural,
    teamChainPoints: integers.optional(),
    teamChainPointLimits: z.record(z.string(), z.int().nonnegative()).optional(),
    extraTurn: z.string().nullable(), seed: natural, turnLimit: z.int(),
    stage: z.object({ limit: stageTurnLimit, countedTurns: natural, result: stageResult.optional() }).optional()
});
export const eventSchema = z.object({ kind: z.string().min(1), data: z.record(z.string(), z.unknown()) });
export const outcomeSchema = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('victory'), team: z.string() }),
    z.object({ kind: z.enum(['ongoing', 'draw', 'stage_turn_limit_failed']) })
]);
const actionOption = z.object({
    skillId: z.string(), policy: z.enum(['none', 'unrestricted', 'select']),
    count: z.int().nonnegative().nullable(), eligibleTargets: z.array(z.string()),
    burstLevel: z.int().min(0).max(3).default(0), apCost: z.int().nonnegative().default(0), available: z.boolean().default(true),
    cpCost: z.int().positive().optional()
});
export const decisionSchema = z.object({
    actorId: z.string(), turnSource: z.string(), turn: natural,
    options: z.array(actionOption.refine(option => option.policy === 'unrestricted' ? option.count === null :
        option.policy === 'none' ? option.count === 0 : option.count !== null)),
    presentation: z.array(actionOption.extend({
        order: z.int(), slot: z.int().nullable(), name: z.string().nullable(), cooldown: z.int(),
        reason: z.enum(['cooldown', 'locked', 'ap', 'cp', 'targets', 'condition']).nullable(),
        extraTurn: z.boolean(), pureHeal: z.boolean(), recommendedTargets: z.array(z.string())
    })).optional()
});
const observations = z.array(z.object({ afterEvent: z.int().positive(), kind: z.enum(['action', 'settled']), state: stateSchema })).optional();
const damageCoverage = z.object({ resolvedRequests: z.int().nonnegative(), unquantifiedContacts: z.int().nonnegative(),
    modeledHpLost: natural, totalHpLost: natural.nullable() });
const diagnosticGoal = z.object({
    name: z.string(), event: z.enum(['skill_used', 'status_applied', 'status_removed', 'unquantified_contact']),
    actorId: z.string().optional(), skillId: z.string().optional(), statusId: z.string().optional(),
    minimum: z.int().positive().optional(), requireQuantifiedDamage: z.boolean().optional()
});
const diagnosticRequest = z.object({ op: z.literal('diagnose_analysis'), mode: z.enum(['seed', 'exact']),
    documents: documentListSchema, depth: z.int().min(0).max(5), goals: z.array(diagnosticGoal).min(1).max(16) });
const selectedAction = z.object({ actorId: z.string(), skillId: z.string(),
    burstLevel: z.int(), targets: z.array(z.string()) });
const probabilitySite = z.object({ kind: z.string(), sourceId: z.string(), targetId: z.string().nullable(),
    action: z.object({ turn: natural, ordinal: z.int() }).nullable(), triggerId: z.string().nullable(),
    statusInstanceId: natural.nullable() });
const probabilityRequest = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('bernoulli'), site: probabilitySite, probability: rationalSchema }),
    z.object({ kind: z.literal('target'), site: probabilitySite, candidates: z.array(z.string()) }),
    z.object({ kind: z.literal('initial_gauge'), site: probabilitySite })
]);
const exactStep = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('action'), action: selectedAction }),
    z.object({ kind: z.literal('random'), request: probabilityRequest,
        outcome: z.union([z.boolean(), z.string(), z.int().min(0).max(5)]), conditionalWeight: rationalSchema })
]);
const diagnosticReplay = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('seed'), seed: natural }),
    z.object({ kind: z.literal('exact'), weight: rationalSchema, route: z.array(exactStep) })
]);
const analysisDiagnostics = z.object({
    kind: z.literal('analysis_diagnostics'), engine: z.string(), input: diagnosticRequest,
    statistics: z.union([
        z.object({ complete: z.boolean(), visited: natural, completedPaths: z.int(), incompletePaths: z.int(),
            policyRejectedPaths: z.int(), pathsWithUnquantifiedDamage: z.int() }),
        z.object({ complete: z.boolean(), success: rationalSchema, failure: rationalSchema, unexplored: rationalSchema,
            error: rationalSchema, policyRejected: rationalSchema, constraintExcluded: rationalSchema,
            indeterminate: rationalSchema.optional(), total: rationalSchema.optional(), determinate: z.boolean().optional(),
            successLowerBound: rationalSchema.optional(), successUpperBound: rationalSchema.optional() })
    ]),
    counterexamples: z.array(z.object({
        reason: z.enum(['condition_failed', 'no_valid_action', 'limit_reached', 'unquantified_damage',
            'indeterminate', 'constraint_excluded', 'execution_error']),
        detail: z.string().nullable(), end: z.string().nullable(), actions: z.array(selectedAction),
        replay: diagnosticReplay,
        conditions: z.array(z.object({ name: z.string(), verdict: z.enum(['No', 'Unknown']),
            events: z.array(z.object({ index: z.int().nonnegative(), event: eventSchema })) })),
        damageCoverage: damageCoverage.nullable()
    }))
});
const analysisEvent = z.object({
    kind: z.enum(['skill_used', 'status_applied', 'status_removed', 'status_stacks_changed', 'hp_changed',
        'break_entered', 'break_recovered', 'unquantified_contact']),
    actorId: z.string().optional(), skillId: z.string().optional(), actionKind: z.string().optional(), statusId: z.string().optional(),
    sourceId: z.string().optional(), instanceId: natural.optional(), before: z.int().nonnegative().optional(), after: z.int().nonnegative().optional()
});
const occurrence = z.object({ event: analysisEvent, number: z.int().positive() });
const eventRange = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('through_checkpoint') }),
    z.object({ kind: z.literal('before'), anchor: occurrence, fallback: z.literal('battle_end').optional() }),
    z.object({ kind: z.literal('after'), anchor: occurrence }),
    z.object({ kind: z.literal('between'), first: occurrence, last: occurrence, fallback: z.literal('battle_end').optional() })
]);
const damageParticipant = z.union([z.strictObject({ actorId: z.string() }), z.strictObject({ teamId: z.string() })]);
const damageMetric = z.object({ kind: z.literal('damage'), source: damageParticipant.optional(),
    target: damageParticipant.optional(), range: eventRange.optional() });
const damageObjective = z.object({ kind: z.literal('damage'), direction: z.enum(['maximize', 'minimize']), metric: damageMetric });
const analysisMetric = z.discriminatedUnion('kind', [
    damageMetric,
    z.object({ kind: z.literal('count'), event: analysisEvent, range: eventRange.optional() }),
    z.object({ kind: z.literal('state'), field: z.string(), actorId: z.string().optional(), teamId: z.string().optional(),
        skillId: z.string().optional(), statusId: z.string().optional(), stat: z.string().optional(),
        sourceId: z.string().optional(), instanceId: natural.optional() })
]);
type AnalysisExpression =
    | { kind: 'occurs'; event: z.infer<typeof analysisEvent> }
    | { kind: 'victory'; teamId: string }
    | { kind: 'action_prefix'; actions: { actorId: string; skillId: string }[] }
    | { kind: 'precedes'; first: z.infer<typeof occurrence>; last: z.infer<typeof occurrence> }
    | { kind: 'compare'; metric: z.infer<typeof analysisMetric>; operator: 'eq' | 'lt' | 'lte' | 'gt' | 'gte';
        value: number | z.infer<typeof rationalSchema> }
    | { kind: 'and' | 'or'; items: AnalysisExpression[] }
    | { kind: 'not'; item: AnalysisExpression };
const expression: z.ZodType<AnalysisExpression> = z.lazy(() => z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('occurs'), event: analysisEvent }),
    z.object({ kind: z.literal('victory'), teamId: z.string() }),
    z.object({ kind: z.literal('action_prefix'), actions: z.array(z.object({ actorId: z.string(), skillId: z.string() })).min(1).max(32) }),
    z.object({ kind: z.literal('precedes'), first: occurrence, last: occurrence }),
    z.object({ kind: z.literal('compare'), metric: analysisMetric, operator: z.enum(['eq', 'lt', 'lte', 'gt', 'gte']),
        value: z.union([z.number(), rationalSchema]) }),
    z.object({ kind: z.enum(['and', 'or']), items: z.array(expression).min(1).max(32) }),
    z.object({ kind: z.literal('not'), item: expression })
]));
const namedCondition = z.object({ name: z.string(), condition: expression,
    scope: z.enum(['final', 'ever', 'always']).nullish(), checkpointAfter: occurrence.nullish() });
export const analyzeConditionsSchema = z.object({
    op: z.literal('analyze_conditions'), mode: z.enum(['seed', 'exact']), documents: documentListSchema,
    horizon: z.object({ maxDepth: z.int().min(0).max(250) }),
    budget: z.object({ maxNodes: z.int().positive().optional(), maxAttempts: z.int().positive().optional(),
        maxSplits: z.int().nonnegative().optional() }).optional(),
    conditionResult: z.literal('goal_only').optional(),
    goals: z.array(namedCondition).min(1).max(16), constraints: z.array(namedCondition).max(16).optional()
});
const stageTotals = <T extends z.ZodType>(amount: T) => z.object({
    limit: stageTurnLimit, success: amount, defeated: amount, draw: amount, turnLimit: amount,
    unresolved: amount, unquantified: amount
});
export const analysisConditionsResult = analysisDiagnostics.extend({
    kind: z.literal('analysis_conditions'), input: analyzeConditionsSchema,
    stage: z.discriminatedUnion('mode', [
        stageTotals(z.int().nonnegative()).extend({ mode: z.literal('seed') }),
        stageTotals(rationalSchema).extend({ mode: z.literal('exact') })
    ]).optional(),
    statistics: z.union([
        z.object({ complete: z.boolean(), visited: natural, completedPaths: z.int(), incompletePaths: z.int(),
            policyRejectedPaths: z.int(), pathsWithUnquantifiedDamage: z.int(), successPaths: z.int(),
            failurePaths: z.int(), indeterminatePaths: z.int(), constraintExcludedPaths: z.int(), noValidActionPaths: z.int() }),
        z.object({ complete: z.boolean(), determinate: z.boolean(), success: rationalSchema, failure: rationalSchema, total: rationalSchema,
            unexplored: rationalSchema, error: rationalSchema, policyRejected: rationalSchema, constraintExcluded: rationalSchema,
            indeterminate: rationalSchema, successLowerBound: rationalSchema, successUpperBound: rationalSchema,
            stoppedMass: rationalSchema.optional(), attempts: natural.optional(), splits: natural.optional(),
            choiceNodes: natural.optional(), settledTurns: natural.optional(), settledEvents: natural.optional() })
    ])
});
const inverseChoice = z.object({ skillId: z.string(), burstLevel: z.int().min(0).max(3), targets: z.array(z.string()) });
const inversePolicy = z.discriminatedUnion('kind', [
    z.object({ kind: z.enum(['first_legal', 'recorded']) }),
    z.object({ kind: z.literal('priorities'), actors: z.array(z.object({
        actorId: z.string(), choices: z.array(inverseChoice).min(1).max(16)
    })).min(1).max(32) })
]);
const initialGaugeRequest = z.object({
    op: z.literal('initial_gauge_analysis'), documents: z.array(documentSchema), policy: inversePolicy,
    mode: z.enum(['stratified', 'seed']), seed: natural, winTeam: z.string().min(1),
    maxSamples: z.int().min(1).max(4096), maxSensitivity: z.int().min(0).max(256).optional(),
    maxDepth: z.int().min(1).max(250), maxNodes: z.int().min(1).max(5000),
    maxMilliseconds: z.int().min(1).max(60000).optional()
});
const initialGaugeTrial = z.object({
    seed: natural, bonuses: z.array(z.int().min(0).max(5)), predictedFirst: z.string().nullable(),
    turns: z.array(z.string()), outcome: z.enum(['won', 'lost', 'draw', 'unresolved', 'error']),
    error: z.string().nullable(), nodes: natural, unquantifiedContacts: z.int().nonnegative()
});
export const initialGaugeResult = z.object({
    kind: z.literal('initial_gauge_analysis'), strategy: z.enum(['group_orders', 'first_actor', 'seed', 'seed_single_layer']),
    actors: z.array(z.string()), reversiblePairs: z.array(z.tuple([z.string(), z.string()])),
    gridPoints: z.int().positive(), classificationAssignments: z.int().nonnegative(),
    samples: z.int().nonnegative(), sampleBudgetRemaining: z.int().nonnegative(),
    firstActorCompared: z.int().nonnegative(), firstActorMismatches: z.int().nonnegative(),
    strata: z.array(z.object({ orders: z.array(z.array(z.string())), gridPoints: z.int().positive(),
        mass: rationalSchema, trials: z.array(initialGaugeTrial) })),
    mass: z.object({ win: rationalSchema, loss: rationalSchema, draw: rationalSchema, unrun: rationalSchema,
        unresolved: rationalSchema, error: rationalSchema }),
    sensitivity: z.array(z.object({ kind: z.string(), trial: initialGaugeTrial, changedOrder: z.boolean(), changedOutcome: z.boolean() })),
    unrunSensitivity: z.int().nonnegative(), classificationMs: z.number(), samplingMs: z.number(), sensitivityMs: z.number()
});
export type InitialGaugeRequest = z.infer<typeof initialGaugeRequest>;
const inverseVariable = z.intersection(
    z.discriminatedUnion('field', [
        z.object({ field: z.enum(['speed', 'initial_gauge', 'initial_ap', 'attack', 'defense']) }),
        z.object({ field: z.literal('skill_level'), skillId: z.string() })
    ]),
    z.object({ actorId: z.string() }).and(z.union([
        z.object({ values: z.array(z.number()).min(1).max(64) }),
        z.object({ range: z.object({ start: z.number(), end: z.number(), step: z.number().positive() }) })
    ]))
);
const inverseBase = analyzeConditionsSchema.omit({ op: true, mode: true, budget: true, conditionResult: true }).extend({
    op: z.literal('inverse_search'),
    evidenceDetail: z.literal('summary').optional(),
    objective: damageObjective.optional(),
    variables: z.array(inverseVariable).min(1).max(6),
    minSuccess: z.union([z.number(), rationalSchema]),
    policy: inversePolicy
});
const inverseBudget = z.object({ maxNodes: z.int().min(1).max(5000).optional(),
    maxCombinations: z.int().min(1).max(256).optional() });
const inverseRequest = z.discriminatedUnion('mode', [
    inverseBase.extend({ mode: z.literal('seed'), seeds: z.array(natural).min(1).max(64),
        budget: inverseBudget.extend({ maxSeeds: z.int().min(1).max(64).optional() }).optional() }),
    inverseBase.extend({ mode: z.literal('exact'), budget: inverseBudget.extend({
        maxAttempts: z.int().min(1).max(5000).optional(), maxSplits: z.int().min(0).max(1000).optional()
    }).optional() })
]);
const seedStatus = z.enum(['success', 'failure', 'undetermined', 'constraint_excluded', 'policy_rejected', 'error']);
const inverseEvidence = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('seed'), complete: z.boolean(), unrunSeeds: z.array(natural),
        samples: z.array(z.object({ seed: natural, status: seedStatus, error: z.string().nullable() })), successLowerBound: rationalSchema, successUpperBound: rationalSchema }),
    z.object({ kind: z.literal('seed_summary'), complete: z.boolean(),
        sampleCount: z.int().nonnegative(), unrunSeedCount: z.int().nonnegative(), firstUnrunSeed: natural.nullable(),
        groups: z.array(z.object({ status: seedStatus, count: z.int().positive(), representativeSeed: natural })),
        successLowerBound: rationalSchema, successUpperBound: rationalSchema }),
    z.object({ kind: z.literal('exact'), complete: z.boolean(),
        success: rationalSchema, failure: rationalSchema, indeterminate: rationalSchema, total: rationalSchema,
        unexplored: rationalSchema, error: rationalSchema, policyRejected: rationalSchema, constraintExcluded: rationalSchema,
        successLowerBound: rationalSchema, successUpperBound: rationalSchema,
        attempts: natural, choiceNodes: natural, splits: natural, attemptLimitReached: z.boolean(),
        nodeLimitReached: z.boolean(), splitLimitReached: z.boolean(), errors: z.array(z.string()) }),
    z.object({ kind: z.literal('error'), complete: z.literal(false), message: z.string() })
]);
const inverseValues = z.array(z.string());
export const inverseResult = z.object({ kind: z.literal('inverse_search'), engine: z.string(), input: inverseRequest,
    axes: z.array(inverseValues), candidates: z.array(z.object({
        values: inverseValues, verdict: z.enum(['success', 'failure', 'undetermined', 'constraint_excluded']),
        evidence: inverseEvidence, objective: rationalSchema.nullable().optional()
    })), bestIndex: z.int().nonnegative().nullable().optional(), isProvenOptimal: z.boolean().optional(), minimumObserved: inverseValues.nullable(), isProvenMinimumOnGrid: z.boolean(),
    boundaries: z.array(z.object({ axis: z.int().nonnegative(), passing: inverseValues, failing: inverseValues })),
    untested: z.array(inverseValues), untestedCount: natural, complete: z.boolean()
});
export type InverseSearchRequest = z.infer<typeof inverseRequest>;
export type InverseSearchResult = z.infer<typeof inverseResult>;

const opponentActor = z.object({
    actorId: z.string().min(1), choices: z.array(z.object({
        skillId: z.string().min(1), burstLevel: z.int().min(0).max(3), targets: z.array(z.string()).max(32)
    })).min(1).max(16)
});
const legalOpponentPolicy = z.strictObject({
    skillSlots: z.array(z.int().min(1).max(3)).min(1).max(3).refine(slots => new Set(slots).size === slots.length).optional(),
    burst: z.enum(['never', 'highest_available']).optional(),
    targets: z.enum(['legal_order', 'lowest_hp']).optional()
});
export type LegalOpponentPolicy = z.infer<typeof legalOpponentPolicy>;
const sidePolicyFields = {
    actors: z.array(opponentActor).min(1).max(32).optional(),
    legalPolicy: legalOpponentPolicy.optional(),
    firstLegal: z.literal(true).optional()
};
const oneSidePolicy = (row: { actors?: unknown; legalPolicy?: unknown; firstLegal?: true }) =>
    [row.actors, row.legalPolicy, row.firstLegal].filter(value => value !== undefined).length === 1;
export type OpponentSidePolicy = { actors: z.infer<typeof opponentActor>[] } | { legalPolicy: LegalOpponentPolicy } | { firstLegal: true };
const opponentFields = {
    op: z.literal('evaluate_opponents'), teamId: z.string().min(1),
    requireBattleEnd: z.boolean().optional(),
    witness: z.object({ policyId: z.string().min(1), hypothesisId: z.string().min(1) }).optional(),
    policies: z.array(z.object({ id: z.string().min(1), ...sidePolicyFields }).refine(oneSidePolicy)).min(1).max(8),
    hypotheses: z.array(z.object({
        id: z.string().min(1), ...sidePolicyFields,
        weight: z.union([z.number().nonnegative(), rationalSchema]).optional(),
        fighters: z.array(z.object({ actorId: z.string(), definitionId: z.string(), fighter: z.string().min(1).max(8192) })).max(32)
    }).refine(oneSidePolicy)).min(1).max(12)
};
type OpponentFields = z.infer<z.ZodObject<typeof opponentFields>>;
type OpponentEvaluation<Mode extends 'seed' | 'exact'> =
    Omit<Extract<InverseSearchRequest, { mode: Mode }>, 'op' | 'variables' | 'policy' | 'objective'> & OpponentFields;
type StratifiedOpponentEvaluation = OpponentFields & Pick<InitialGaugeRequest, 'documents' | 'seed' |
    'maxSamples' | 'maxSensitivity' | 'maxDepth' | 'maxNodes' | 'maxMilliseconds'> & {
    mode: 'stratified'; minSuccess: number | z.infer<typeof rationalSchema>;
};
export type OpponentEvaluationRequest = OpponentEvaluation<'seed'> | OpponentEvaluation<'exact'> | StratifiedOpponentEvaluation;
const probabilityBounds = z.object({ lower: rationalSchema, upper: rationalSchema });
const hypothesisAggregate = z.object({ mean: probabilityBounds, worst: probabilityBounds, weighted: probabilityBounds.nullable() });
const opponentWitness = z.object({
    replay: z.union([z.object({ kind: z.literal('seed'), seed: natural,
        initialGaugeBonuses: z.record(z.string(), z.int().min(0).max(5)) }), diagnosticReplay]),
    actions: z.array(selectedAction), initialState: stateSchema.nullable(),
    state: stateSchema, outcome: outcomeSchema, events: z.array(eventSchema), damageCoverage
});
export type OpponentWitness = z.infer<typeof opponentWitness>;
const opponentEvidence = z.object({
    verdict: z.enum(['success', 'failure', 'undetermined', 'constraint_excluded']),
    goalObservations: z.array(z.object({ name: z.string(), observed: z.array(z.enum(['Yes', 'No', 'Unknown'])) })),
    evidence: z.union([inverseEvidence, initialGaugeResult.extend({ complete: z.boolean() })]), success: probabilityBounds, observedMass: rationalSchema,
    victoryRate: rationalSchema.nullable(), expectedSurvivors: rationalSchema.nullable(), expectedDamage: rationalSchema.nullable(),
    witnesses: z.object({ win: opponentWitness.nullable(), loss: opponentWitness.nullable() }).optional()
});
export const opponentResult = z.object({
    kind: z.literal('opponent_hypothesis_evaluation'), engine: z.string(), teamId: z.string(),
    hypotheses: z.array(z.object({ id: z.string(), weight: rationalSchema.nullable() })),
    policies: z.array(z.object({ id: z.string(), information: z.literal('public_legal_choices'),
        results: z.array(opponentEvidence), aggregate: hypothesisAggregate })),
    completeInformation: z.object({ information: z.literal('hypothesis_id'), aggregate: hypothesisAggregate,
        results: z.array(z.object({ hypothesisId: z.string(), policyId: z.string(), success: probabilityBounds })) })
});
export type OpponentEvaluationResult = z.infer<typeof opponentResult>;

export type SlotSpecProfile = { id: string; effectiveLevel?: number; transcendence?: number;
    skills?: Partial<Record<'first' | 'second' | 'ultimate', number>> };
type OpponentTeamSpec<Mode extends OpponentEvaluationRequest['mode']> =
    Omit<Extract<OpponentEvaluationRequest, { mode: Mode }>, 'op' | 'hypotheses'> & {
        op: 'evaluate_opponent_team_specs';
        teamSpec: {
            inventory: Omit<ImportRequest, 'op' | 'includeInventory'>;
            slots: { actorId: string; position: number; profiles: SlotSpecProfile[] }[];
            accountProfiles: { id: string; archiveLevel?: number; gifts?: Record<string, number> }[];
            budget: number;
        } & OpponentSidePolicy;
    };
export type OpponentTeamSpecRequest = OpponentTeamSpec<'seed'> | OpponentTeamSpec<'exact'> | OpponentTeamSpec<'stratified'>;
// The workspace stores shared documents and the projected opponent inventory once per comparison.
const savedLobbySide = z.object({ legalPolicy: legalOpponentPolicy.optional(), firstLegal: z.literal(true).optional() });
const savedLobbyProfile = z.object({
    id: z.string().min(1).max(64), effectiveLevel: z.int().min(1).max(120).optional(), transcendence: z.int().min(0).max(100).optional(),
    skills: z.object({ first: z.int().min(1).max(5).optional(), second: z.int().min(1).max(5).optional(), ultimate: z.int().min(1).max(5).optional() }).optional()
});
const savedLobbyFields = {
    op: z.literal('evaluate_opponent_team_specs'), teamId: z.string().min(1),
    requireBattleEnd: z.literal(true),
    policies: z.array(savedLobbySide.extend({ id: z.string().min(1).max(100) }).refine(oneSidePolicy)).min(1).max(2),
    teamSpec: savedLobbySide.extend({
        slots: z.array(z.object({ actorId: z.string().min(1), position: z.int().min(1).max(4),
            profiles: z.array(savedLobbyProfile).min(1).max(12) })).length(4),
        accountProfiles: z.array(z.object({ id: z.string().min(1).max(64), archiveLevel: z.int().min(0).max(10000).optional(),
            gifts: z.record(z.string().regex(/^[1-9]\d*$/), z.int().min(1).max(100)).optional() })).min(1).max(12),
        budget: z.int().min(1).max(12)
    }).refine(oneSidePolicy)
};
export const pvpLobbyRequestSchema = z.discriminatedUnion('mode', [
    inverseRequest.options[0].omit({ op: true, documents: true, variables: true, policy: true, objective: true }).extend({
        ...savedLobbyFields, seeds:z.array(natural.refine(raw=>/^\d+$/.test(raw)&&BigInt(raw)<=18446744073709551615n)).min(1).max(64)
            .refine(values=>values.every(raw=>/^\d+$/.test(raw))&&new Set(values.map(raw=>BigInt(raw).toString())).size===values.length)
    }),
    inverseRequest.options[1].omit({ op: true, documents: true, variables: true, policy: true, objective: true }).extend(savedLobbyFields),
    initialGaugeRequest.omit({op:true,documents:true,policy:true,winTeam:true,mode:true}).extend({
        ...savedLobbyFields, mode:z.literal('stratified'), minSuccess:z.union([z.number(),rationalSchema]),
        seed:natural.refine(raw=>/^\d+$/.test(raw)&&BigInt(raw)<=18446744073709551615n)
    })
]);
const teamSpecCandidate = z.object({
    id: z.string(), accountProfileId: z.string(), accountUncertainty: z.array(z.string()),
    slotProfiles: z.array(z.object({ actorId: z.string(), profileId: z.string() })).length(4)
});
export const opponentTeamSpecResult = z.object({
    kind: z.literal('opponent_team_spec_evaluation'), evaluation: opponentResult.nullable(),
    coverage: z.object({ total: z.int().nonnegative(), attempted: z.int().nonnegative(), unexplored: z.int().nonnegative(), unassemblable: z.int().nonnegative() }),
    candidates: z.array(z.union([
        teamSpecCandidate.extend({ status: z.literal('unassemblable'), errors: z.array(z.object({ actorId: z.string(), reason: z.string() })) }),
        teamSpecCandidate.extend({ status: z.enum(['evaluated', 'evaluated_unconfirmed']), slots: z.array(z.object({
            actorId: z.string(), profileId: z.string(), effectiveLevel: z.int().nonnegative(), transcendence: z.int().nonnegative(),
            skillLevels: z.array(z.int().nonnegative().nullable()).length(3),
            levels: z.record(z.string(),z.int().positive()).optional(),
            confirmed: z.object({ effectiveLevel: z.int().nonnegative().nullable(), transcendence: z.int().nonnegative().nullable(),
                skillLevels: z.array(z.int().nonnegative().nullable()).length(3) }),
            assumptions: z.array(z.string()), diagnostics: z.array(z.string()), unsupported: z.array(z.string()),
            stats: z.record(z.string(), z.string())
        })).length(4) })
    ]))
});
export type OpponentTeamSpecResult = z.infer<typeof opponentTeamSpecResult>;

const gearObjective = z.discriminatedUnion('kind', [
    damageObjective,
    z.object({ kind: z.literal('success_probability') }),
    z.object({ kind: z.enum(['attack', 'speed']), actorId: z.string() })
]);
const gearBase = inverseBase.omit({ op: true, variables: true }).extend({
    op: z.literal('optimize_gear'),
    actors: z.array(z.object({ actorId: z.string(), characterId: natural })).min(1).max(8),
    slots: z.array(z.object({ actorId: z.string(), slot: z.string(), candidates: z.array(natural.nullable()).min(1).max(32) })).min(1).max(12),
    objective: z.union([gearObjective, z.object({ kind: z.literal('min_changes') })])
});
const gearBudget = inverseBudget.extend({ maxCombinations: z.int().min(1).max(128).optional() });
const gearModes = {
    seed: gearBase.extend({ mode: z.literal('seed'), seeds: z.array(natural).min(1).max(64),
        budget: gearBudget.extend({ maxSeeds: z.int().min(1).max(64).optional() }).optional() }),
    exact: gearBase.extend({ mode: z.literal('exact'), budget: gearBudget.extend({
        maxAttempts: z.int().min(1).max(5000).optional(), maxSplits: z.int().min(0).max(1000).optional()
    }).optional() })
};
const gearInput = z.discriminatedUnion('mode', [gearModes.seed, gearModes.exact]);
const gearAssignment = z.object({ characterId: natural, slot: z.string(), itemId: natural.nullable() });
const gearCandidate = z.object({
    assignment: z.array(gearAssignment),
    changes: z.array(gearAssignment.omit({ itemId: true }).extend({ before: natural.nullable(), after: natural.nullable() })),
    stats: z.record(z.string(), z.record(z.string(), z.string())),
    verdict: z.enum(['success', 'failure', 'undetermined', 'constraint_excluded']),
    goalObservations: z.array(z.object({ name: z.string(), observed: z.array(z.enum(['Yes', 'No', 'Unknown'])) })),
    objective: rationalSchema.nullable(), evidence: inverseEvidence,
    deferred: z.record(z.string(), z.array(z.string())),
    specEvidence: z.record(z.string(), specEvidence).optional()
});
export const gearResult = z.object({
    kind: z.literal('gear_optimization'), engine: z.string(), input: gearInput, inventoryVersion: importVersionSchema,
    baseline: gearCandidate, candidates: z.array(gearCandidate), slotProduct: natural,
    legalAssignments: z.int().nonnegative(), assignmentNodes: z.int().positive(), duplicateAssignmentsExcluded: z.int().nonnegative(),
    untested: z.array(z.array(gearAssignment)), bestIndex: z.int().nonnegative().nullable(), isProvenOptimal: z.boolean()
});
export type GearOptimizationRequest = z.infer<typeof gearInput> & { inventory: Omit<ImportRequest, 'op' | 'includeInventory'> };
export type GearOptimizationResult = z.infer<typeof gearResult>;

const partyFields = {
    op: z.literal('optimize_party'), teamId: z.string(), duplicates: z.enum(['definition', 'instance', 'allow']),
    baselineInstances: z.record(z.string(), z.string()).optional(), objective: gearObjective,
    slots: z.array(z.object({ actorId: z.string(), candidates: z.array(z.object({
        id: z.string(), definitionId: z.string(), instanceId: z.string().optional(), fighter: z.string().min(1).max(8192)
    })).min(1).max(16) })).min(1).max(6)
};
export const partyRequest = z.discriminatedUnion('mode', [
    gearModes.seed.omit({ actors: true }).extend(partyFields),
    gearModes.exact.omit({ actors: true }).extend(partyFields)
]);
const partyAssignment = z.array(z.object({ actorId: z.string(), teamId: z.string(), definitionId: z.string(),
    instanceId: z.string().nullable(), candidateId: z.string().nullable() }));
const partyCandidate = gearCandidate.omit({ assignment: true, changes: true, stats: true, deferred: true, specEvidence: true }).extend({
    assignment: partyAssignment,
    changes: z.array(z.object({ actorId: z.string(), beforeDefinitionId: z.string(), afterDefinitionId: z.string(),
        candidateId: z.string(), beforeInstanceId: z.string().nullable(), afterInstanceId: z.string().nullable() })),
    verdict: z.enum(['success', 'failure', 'undetermined', 'constraint_excluded', 'execution_error'])
});
export const partyResult = z.object({ kind: z.literal('party_optimization'), engine: z.string(), input: partyRequest,
    baseline: partyCandidate, candidates: z.array(partyCandidate), slotProduct: z.int(), legalAssignments: z.int(),
    evaluatedCount: z.int(), completedCount: z.int(), untestedCount: z.int(), untested: z.array(partyAssignment),
    budgetExhausted: z.boolean(), bestIndex: z.int().nullable(), isProvenOptimal: z.boolean()
});
export type PartyOptimizationRequest = z.infer<typeof partyRequest>;
export type PartyOptimizationResult = z.infer<typeof partyResult>;

const jointStrategy = z.enum(['joint', 'party_first', 'gear_first', 'alternating']);
const jointParty = z.object({
    teamId: partyFields.teamId, duplicates: partyFields.duplicates, slots: partyFields.slots,
    baselineInstances: partyFields.baselineInstances
});
const jointFields = {
    op: z.literal('optimize_joint'), party: jointParty, strategy: jointStrategy.optional(),
    slots: z.array(gearBase.shape.slots.element).max(12)
};
export const jointRequest = z.discriminatedUnion('mode', [
    gearModes.seed.omit({ actors: true }).extend(jointFields),
    gearModes.exact.omit({ actors: true }).extend(jointFields)
]);
const jointGearPlacement = gearAssignment.extend({ actorId: z.string() });
const jointAssignment = z.object({ index: z.int().nonnegative(), partyIndex: z.int().nonnegative(),
    party: partyAssignment, gear: z.array(jointGearPlacement) });
export const jointResult = z.object({
    kind: z.literal('joint_optimization'), engine: z.string(), strategy: jointStrategy,
    candidateAssignments: z.int().nonnegative(), evaluatedCount: z.int().nonnegative(), maxCombinations: z.int().positive(),
    budgetExhausted: z.boolean(), untested: z.array(jointAssignment), bestIndex: z.int().nonnegative().nullable(),
    isProvenOptimal: z.boolean(), candidates: z.array(z.discriminatedUnion('loadoutStatus', [
        jointAssignment.extend({ loadoutStatus: z.literal('rejected'), result: z.null(), specEvidence: z.record(z.string(), specEvidence) }),
        jointAssignment.extend({ loadoutStatus: z.enum(['evaluatable', 'unconfirmed']), result: gearCandidate.extend({
            assignment: z.array(jointGearPlacement),
            evaluationInputs: z.record(z.string(), z.object({
                growth: z.int().nonnegative(), hp: z.int().positive(), ap: z.int().nonnegative(), gauge: z.string(),
                levels: z.record(z.string(), z.int().positive()),
                equipment: z.record(z.string(), z.object({
                    stars: z.int().nonnegative().nullable(), enhancement: z.int().nonnegative().nullable(),
                    breakthrough: breakthroughSchema.optional()
                }))
            })).nullish()
        }) })
    ]))
});
export type JointOptimizationRequest = z.infer<typeof jointRequest> & { inventory: Omit<ImportRequest, 'op' | 'includeInventory'> };
export type JointOptimizationResult = z.infer<typeof jointResult>;

const multiPartyGoal = z.enum(['all_success', 'success_count', 'sum']);
const reusePolicy = z.enum(['allow', 'forbid']);
export const multiPartyRequest = z.object({
    op: z.literal('optimize_multi_party'), goal: multiPartyGoal, characterReuse: reusePolicy, equipmentReuse: reusePolicy,
    maxAssignments: z.int().min(1).max(4096).optional(),
    battles: z.array(z.object({ id: z.string().min(1), weight: z.union([z.number(), rationalSchema]).optional(),
        request: jointRequest })).min(2).max(8)
});
const multiPartyAssignment = z.object({ index: z.int(), status: z.enum([
    'scored', 'goal_failed', 'character_reuse', 'equipment_reuse', 'loadout_rejected', 'indeterminate',
    'unexplored_battle', 'unexplored_assignment'
]), successfulBattles: z.int().nonnegative(), score: rationalSchema.nullable(), determinate: z.boolean(),
    choices: z.array(z.object({ battleId: z.string(), candidateIndex: z.int().nonnegative() })) });
const multiPartyBattleCandidate = z.intersection(z.union([
    jointResult.shape.candidates.element,
    jointAssignment.extend({ loadoutStatus: z.undefined().optional() })
]), z.object({ equippedItemIds: z.array(natural), determinate: z.boolean().optional() }));
export const multiPartyResult = z.object({
    kind: z.literal('multi_party_optimization'), engine: z.string(), goal: multiPartyGoal,
    candidateAssignments: z.int().nonnegative(), visitedAssignments: z.int().nonnegative(),
    assignments: z.array(multiPartyAssignment), bestIndex: z.int().nonnegative().nullable(), isProvenOptimal: z.boolean(),
    independentBest: multiPartyAssignment.nullable(), battles: z.array(z.object({ id: z.string(), evaluations: z.int().nonnegative(),
        candidates: z.array(multiPartyBattleCandidate) }))
});
export type MultiPartyOptimizationRequest = Omit<z.infer<typeof multiPartyRequest>, 'battles'> & {
    battles: (Omit<z.infer<typeof multiPartyRequest>['battles'][number], 'request'> & { request: JointOptimizationRequest })[];
};
export type MultiPartyOptimizationResult = z.infer<typeof multiPartyResult>;

const planBatch = z.object({
    kind: z.literal('plan_batch'),
    results: z.array(z.discriminatedUnion('ok', [
        z.object({ ok: z.literal(true), data: z.object({
            kind: z.enum(['simulation_ended', 'turn_limit']), state: stateSchema, outcome: outcomeSchema,
            damageCoverage, events: z.array(eventSchema)
        }) }),
        z.object({ ok: z.literal(false), code: z.string(), message: z.string() })
    ])),
    statistics: z.object({
        advances: z.int().nonnegative(), submissions: z.int().nonnegative(), settledTurns: z.int().nonnegative(),
        generatedEvents: natural, reusedSubmissions: natural, reusedAdvances: natural
    })
});
const boundaryStrategy = z.enum(['uniform', 'adaptive']);
const boundaryVariable = z.object({ actorId: z.string(), field: z.string(), skillId: z.string().optional(),
    equipmentId: z.string().optional() }).and(z.union([
    z.object({ values: z.array(z.number()).min(2).max(64) }),
    z.object({ range: z.object({ start: z.number(), end: z.number(), step: z.number().positive() }) })
]));
export type BattleBoundaryRequest = Omit<Extract<InverseSearchRequest, { mode: 'seed' }>, 'op' | 'variables' | 'objective'>
    & { op: 'find_battle_boundaries'; variable: z.infer<typeof boundaryVariable>; strategy?: z.infer<typeof boundaryStrategy> };
const boundaryRange = z.object({ beforeIndex: z.int().nonnegative(), afterIndex: z.int().nonnegative() });
const boundaryReplay = z.object({ events: z.array(eventSchema), state: stateSchema, damageCoverage, end: z.string(),
    decisions: z.array(z.object({ actorId: z.string(), options: z.array(z.object({
        skillId: z.string(), burstLevel: z.int(), available: z.boolean()
    })) }))
});
const boundaryPoint = z.object({
    index: z.int().nonnegative(), value: z.string(), complete: z.boolean(),
    successLowerBound: rationalSchema, successUpperBound: rationalSchema,
    samples: z.array(z.object({ seed: natural, goal: z.enum(['Yes', 'No', 'Unknown']), replay: boundaryReplay.nullable() }))
});
export const boundaryResult = z.object({
    kind: z.literal('battle_boundaries'), engine: z.string(), strategy: boundaryStrategy,
    grid: z.array(z.string()), evaluatedCount: z.int().nonnegative(), candidates: z.array(boundaryPoint),
    boundaries: z.array(boundaryRange.extend({
        provenOnGrid: z.boolean(), successDelta: rationalSchema.nullable(),
        firstEventDifferences: z.array(z.object({ seed: natural, event: z.object({
            index: z.int().nonnegative(), before: eventSchema.nullable(), after: eventSchema.nullable()
        }).nullable() }))
    })),
    unresolved: z.array(boundaryRange), untested: z.array(z.int().nonnegative()), complete: z.boolean()
});
export type BattleBoundaryResult = z.infer<typeof boundaryResult>;

type PlanAction = { actorId: string; skillId: string; targets: string[]; burstLevel?: number };

const policyAction = z.object({ skillId: z.string(), targets: z.array(z.string()).max(32),
    burstLevel: z.int().min(0).max(3).optional() });
const priorityPolicy = z.object({
    actions: z.array(policyAction.extend({ actorId: z.string().optional() })).max(64),
    otherwise: z.enum(['first_legal', 'reject']).optional()
});
const replayPolicy = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('priority'), priority: priorityPolicy }),
    z.object({ kind: z.literal('observations'), otherwise: z.literal('baseline'),
        rules: z.array(z.object({ observation: z.string().regex(/^[0-9A-F]{64}$/), action: policyAction })).max(512) })
]);
const exactPolicyBudget = {
    maxNodes: z.int().min(1).max(5000).optional(),
    maxAttempts: z.int().min(1).max(5000).optional(),
    maxSplits: z.int().min(0).max(1024).optional()
};
const seedPolicyBudget = { maxNodes: z.int().min(1).max(512).optional(), seeds: z.array(natural).min(1).max(32) };
const policyOptions = z.object({
    optimize: z.union([z.object({ teamId: z.string() }).strict(), z.object({ actorId: z.string() }).strict()]),
    baseline: priorityPolicy, opponent: priorityPolicy, victoryTeam: z.string().optional(),
    horizon: z.object({ maxDepth: z.int().min(1).max(250) }),
    goals: z.array(namedCondition).min(1).max(16).optional(), constraints: z.array(namedCondition).max(16).optional(),
    allowedActions: z.array(z.object({ actorId: z.string(), skillId: z.string(),
        targetId: z.string(), burstLevel: z.int().min(0).max(3) }).partial()).min(1).max(64).optional(),
    search: z.discriminatedUnion('mode', [
        z.object({ mode: z.literal('exact'), ...exactPolicyBudget }),
        z.object({ mode: z.literal('seed'), ...seedPolicyBudget, candidates: z.array(priorityPolicy).min(1).max(8) }),
        z.object({ mode: z.literal('replay'), policy: replayPolicy })
    ]),
    verification: z.discriminatedUnion('mode', [
        z.object({ mode: z.literal('exact'), ...exactPolicyBudget }),
        z.object({ mode: z.literal('seed'), ...seedPolicyBudget })
    ])
});
const policyRequest = z.discriminatedUnion('op', [
    policyOptions.extend({ op: z.literal('search_policy'), documents: documentListSchema,
        prefix: z.int().nonnegative().optional() }),
    policyOptions.extend({ op: z.literal('search_policy_from_decision'), decisionId: handle })
]);
const policySelectedAction = z.object({ actorId: z.string(), action: policyAction });
const exactPolicyWork = z.object({ attempts: natural, splits: natural, choiceNodes: natural, depthReached: z.int(),
    attemptLimitReached: z.boolean(), nodeLimitReached: z.boolean(), splitLimitReached: z.boolean() });
const policyMass = z.object({ success: rationalSchema, failure: rationalSchema, indeterminate: rationalSchema,
    policyRejected: rationalSchema, constraintExcluded: rationalSchema, unexplored: rationalSchema, error: rationalSchema,
    lower: rationalSchema, upper: rationalSchema });
const exactPolicyEvaluation = policyMass.extend({ mode: z.literal('exact'), work: exactPolicyWork,
    counterexamples: z.array(z.object({ disposition: z.string(), mass: rationalSchema, actions: z.array(policySelectedAction),
        branch: z.array(z.string()) })) });
const seedPolicyEvaluation = policyMass.extend({ mode: z.literal('seed'),
    work: z.object({ seeds: z.int(), visitedNodes: natural }),
    counterexamples: z.array(z.object({ disposition: z.string(), seed: natural, actions: z.array(policySelectedAction) })) });
const policyEvaluation = z.discriminatedUnion('mode', [exactPolicyEvaluation, seedPolicyEvaluation]);
export const policyResult = z.object({ kind: z.literal('policy_search'), engine: z.string(), input: policyRequest,
    policy: replayPolicy, firstActions: z.array(policySelectedAction), verification: policyEvaluation, baseline: policyEvaluation,
    search: z.discriminatedUnion('mode', [
        z.object({ mode: z.literal('exact'), work: exactPolicyWork, lower: rationalSchema, upper: rationalSchema,
            explorationComplete: z.boolean(), omittedObservationRules: z.int() }),
        z.object({ mode: z.literal('seed'), selectedIndex: z.int(), candidates: z.array(seedPolicyEvaluation) }),
        z.object({ mode: z.literal('replay') })
    ]),
    optimalityProven: z.boolean(), optimalUpperBound: rationalSchema });
export type PolicySearchRequest = z.infer<typeof policyRequest>;
export type PolicySearchResult = z.infer<typeof policyResult>;

const dataSchema = z.discriminatedUnion('kind', [
    jointResult, multiPartyResult,
    catalog, analysis, outerplaneImport, analysisDiagnostics, analysisConditionsResult, inverseResult, gearResult, partyResult, planBatch,
    z.object({ kind: z.literal('prefix_analysis'), actor: z.string(), visited: natural, paths: z.int(), complete: z.boolean(),
        pathsWithUnquantifiedDamage: z.int().nonnegative().optional() }),
    opponentResult, opponentTeamSpecResult,
    z.object({ kind: z.literal('ready'), engine: z.string().optional() }),
    boundaryResult, policyResult, initialGaugeResult,
    z.object({ kind: z.literal('released') }),
    z.object({ kind: z.literal('validated'), seed: natural, turnLimit: z.int(), unitCount: z.int() }),
    z.object({ kind: z.enum(['decision', 'input_required']), decisionId: handle, state: stateSchema,
        decision: decisionSchema, events: z.array(eventSchema).optional(), decisionEvents: z.array(eventSchema), observations }),
    z.object({ kind: z.enum(['prepared', 'turn_advanced', 'simulation']), simulationId: handle, state: stateSchema,
        outcome: outcomeSchema, events: z.array(eventSchema).optional(), observations, engine: z.string().optional() }),
    z.object({ kind: z.enum(['simulation_ended', 'turn_limit']), simulationId: handle.optional(), state: stateSchema,
        outcome: outcomeSchema, events: z.array(eventSchema), observations,
        damageCoverage: damageCoverage.optional() })
]);
const errorSchema = z.object({ code: z.string().min(1), message: z.string(),
    location: z.object({ file: z.string(), line: natural, column: natural }).nullable() });
const envelope = { version: z.literal(1), timings: z.record(z.string(), z.number()), runtimeMs: z.number() };
const responseSchema = z.discriminatedUnion('ok', [
    z.object({ ...envelope, ok: z.literal(true), data: dataSchema }),
    z.object({ ...envelope, ok: z.literal(false), error: errorSchema })
]);

export type Document = z.infer<typeof documentSchema>;
export type Rational = z.infer<typeof rationalSchema>;
export type State = z.infer<typeof stateSchema>;
export type Unit = State['units'][number];
export type Event = z.infer<typeof eventSchema>;
export type Outcome = z.infer<typeof outcomeSchema>;
export type Decision = z.infer<typeof decisionSchema>;
export type Data = z.infer<typeof dataSchema>;
export type RuntimeError = z.infer<typeof errorSchema>;
export type Response = z.infer<typeof responseSchema>;
export type Handle = string;
export type Request =
    | MultiPartyOptimizationRequest
    | ImportRequest
    | InverseSearchRequest
    | InitialGaugeRequest
    | OpponentEvaluationRequest
    | OpponentTeamSpecRequest
    | GearOptimizationRequest
    | PartyOptimizationRequest
    | JointOptimizationRequest
    | z.infer<typeof diagnosticRequest>
    | BattleBoundaryRequest
    | PolicySearchRequest
    | z.infer<typeof analyzeConditionsSchema>
    | { op: 'ping' }
    | { op: 'validate' | 'batch' | 'prepare' | 'catalog'; documents: Document[]; observe?: boolean }
    | { op: 'analyze_turn_order'; participants: TurnParticipant[]; actionCount: number }
    | { op: 'batch_plans'; documents: Document[]; plans: { actions: PlanAction[] }[] }
    | { op: 'analyze_prefix'; documents: Document[]; prefix: number; depth: number }
    | { op: 'advance'; simulationId: Handle; observe?: boolean }
    | { op: 'submit'; decisionId: Handle; skillId: string; targets: string[]; burstLevel?: number; observe?: boolean }
    | { op: 'inspect' | 'release'; id: Handle };
export type WorkerRequest = { requestId: number; request: Request };
export type WorkerResponse = { requestId: number } &
    ({ response: Response; workerInitMs: number; interopMs: number; decodeMs: number; bytes: number } | { transportError: string });

export function isResponse(value: unknown): value is Response {
    return responseSchema.safeParse(value).success;
}
