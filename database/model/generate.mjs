// Generates SQL DDL (incl. row-level security) + table catalogue from landbase.model.mjs.
// Usage: node database/model/generate.mjs [--check]   (--check: fail if generated files differ from the committed ones – used in CI)
// Ported from ConBase generate.mjs; LandBase changes: LegalEntityId instead of CompanyId, json type, RLS policy generation.
import { writeFileSync, readFileSync, mkdirSync, existsSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { modules } from './landbase.model.mjs';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const migDir = join(root, 'database', 'migrations');
const docDir = join(root, 'docs', 'generated');
const checkOnly = process.argv.includes('--check');

const TYPES = {
  id: 'bigint', int: 'int', smallint: 'smallint', bit: 'bit', date: 'date', dt: 'datetime2(3)', time: 'time(0)',
  money: 'decimal(19,4)', qty: 'decimal(19,6)', pct: 'decimal(9,4)', code: 'nvarchar(50)', name: 'nvarchar(255)',
  text: 'nvarchar(max)', json: 'nvarchar(max)', guid: 'uniqueidentifier',
};

function parseCol(spec) {
  const m = spec.match(/^(\w+)\s+(enum\([^)]*\)|[\w(),]+?)(\?)?(?:\s*=(.+?))?(?:\s*>([\w.]+))?$/);
  if (!m) throw new Error('Bad column spec: ' + spec);
  const [, name, rawType, nullable, def, fk] = m;
  let sqlType, enumValues = null;
  if (rawType.startsWith('enum(')) {
    enumValues = rawType.slice(5, -1).split(',').map((s) => s.trim());
    sqlType = 'nvarchar(30)';
  } else if (/^str\d+$/.test(rawType)) sqlType = `nvarchar(${rawType.slice(3)})`;
  else if (/^bin\d+$/.test(rawType)) sqlType = `varbinary(${rawType.slice(3)})`;
  else if (TYPES[rawType]) sqlType = TYPES[rawType];
  else throw new Error(`Unknown type ${rawType} in ${spec}`);
  return { name, sqlType, nullable: !!nullable, def: def?.trim(), fk, enumValues, logicalType: rawType };
}

function standardCols(kind) {
  const c = (s) => ({ ...parseCol(s), std: true });
  const head = [], tail = [];
  if (kind !== 'sys') head.push(c('TenantId id >core.Tenant'));
  if (kind === 'biz') head.push(c('LegalEntityId id >core.LegalEntity'));
  if (kind === 'log') tail.push(c('CreatedAt dt=sysutcdatetime()'));
  if (['biz', 'ten', 'line'].includes(kind)) {
    tail.push(c('CreatedAt dt=sysutcdatetime()'), c('CreatedBy id? >core.AppUser'), c('UpdatedAt dt?'), c('UpdatedBy id? >core.AppUser'));
    if (kind !== 'line') tail.push(c('IsDeleted bit=0'));
    tail.push({ name: 'RowVersion', sqlType: 'rowversion', nullable: false, std: true });
  }
  return { head, tail };
}

const KINDS = new Set(['biz', 'ten', 'line', 'log', 'sys']);
const tables = [];
for (const mod of modules) {
  for (const t of mod.tables) {
    if (!KINDS.has(t.kind)) throw new Error(`${mod.schema}.${t.name}: unknown kind ${t.kind}`);
    const own = t.cols.map(parseCol);
    const ownNames = new Set(own.map((c) => c.name));
    const { head, tail } = standardCols(t.kind);
    const cols = [...head.filter((c) => !ownNames.has(c.name)), ...own, ...tail.filter((c) => !ownNames.has(c.name))];
    tables.push({ ...t, schema: mod.schema, module: mod, full: `${mod.schema}.${t.name}`, cols,
      hasIsDeleted: cols.some((c) => c.name === 'IsDeleted') });
  }
}
const tableSet = new Set(tables.map((t) => t.full));

// ---------------------------------------------------------------- validation
const errors = [];
for (const t of tables) {
  const names = new Set();
  for (const c of t.cols) {
    if (names.has(c.name)) errors.push(`${t.full}: duplicate column ${c.name}`);
    names.add(c.name);
    if (c.fk && !tableSet.has(c.fk)) errors.push(`${t.full}.${c.name}: FK target ${c.fk} not found`);
  }
  for (const u of [...(t.uniques || []), ...(t.indexes || [])]) {
    const cs = Array.isArray(u) ? u : u.cols;
    for (const cn of cs) if (!names.has(cn)) errors.push(`${t.full}: index column ${cn} not found`);
  }
  if (t.rls === false && !t.rlsReason) errors.push(`${t.full}: rls:false requires rlsReason`);
  if (t.rls === false && t.kind === 'biz') errors.push(`${t.full}: a biz table cannot opt out of RLS`);
}
if (errors.length) { console.error(errors.join('\n')); process.exit(1); }

// ---------------------------------------------------------------- SQL
const q = (full) => full.split('.').map((p) => `[${p}]`).join('.');
const short = (t) => `${t.schema}_${t.name}`;
const header = (title) => `-- =============================================================================\n-- LANDBASE – ${title}\n-- GENERATED from database/model/landbase.model.mjs – DO NOT EDIT BY HAND\n-- =============================================================================\nSET ANSI_NULLS ON;\nSET QUOTED_IDENTIFIER ON;\nGO\n`;

let sqlSchemas = header('V001 schemas');
for (const s of ['sec', 'rpt', ...new Set(modules.map((m) => m.schema))]) sqlSchemas += `IF SCHEMA_ID(N'${s}') IS NULL EXEC(N'CREATE SCHEMA [${s}]');\nGO\n`;

let sqlTables = header('V002 tables');
let sqlCons = header('V003 foreign keys, unique keys, indexes');
let fkCount = 0, ixCount = 0, ckCount = 0;

for (const t of tables) {
  const lines = [`    [Id] bigint IDENTITY(1,1) NOT NULL CONSTRAINT [PK_${short(t)}] PRIMARY KEY CLUSTERED`];
  for (const c of t.cols) {
    let l = `    [${c.name}] ${c.sqlType} ${c.nullable ? 'NULL' : 'NOT NULL'}`;
    if (c.def !== undefined) l += ` CONSTRAINT [DF_${short(t)}_${c.name}] DEFAULT (${c.def})`;
    lines.push(l);
  }
  for (const comp of t.computed || []) lines.push(`    ${comp.replace(/^(\w+)/, '[$1]')}`);
  for (const c of t.cols.filter((c) => c.enumValues)) {
    lines.push(`    CONSTRAINT [CK_${short(t)}_${c.name}] CHECK ([${c.name}] IN (${c.enumValues.map((v) => `N'${v}'`).join(', ')}))`);
    ckCount++;
  }
  for (const c of t.cols.filter((c) => c.logicalType === 'json')) {
    lines.push(`    CONSTRAINT [CK_${short(t)}_${c.name}_json] CHECK (${c.nullable ? `[${c.name}] IS NULL OR ` : ''}ISJSON([${c.name}]) = 1)`);
    ckCount++;
  }
  let n = 0;
  for (const ck of t.checks || []) { lines.push(`    CONSTRAINT [CK_${short(t)}_${++n}] CHECK (${ck})`); ckCount++; }
  sqlTables += `IF OBJECT_ID(N'${t.full}', N'U') IS NULL\nCREATE TABLE ${q(t.full)} (\n${lines.join(',\n')}\n);\nGO\n`;

  for (const c of t.cols.filter((c) => c.fk)) {
    const fkName = `FK_${short(t)}_${c.name}`;
    sqlCons += `IF OBJECT_ID(N'${t.schema}.${fkName}', N'F') IS NULL ALTER TABLE ${q(t.full)} ADD CONSTRAINT [${fkName}] FOREIGN KEY ([${c.name}]) REFERENCES ${q(c.fk)}([Id]);\n`;
    fkCount++;
  }
  const leading = new Set();
  (t.uniques || []).forEach((u, i) => {
    const cs = Array.isArray(u) ? u : u.cols;
    const where = Array.isArray(u) ? (t.hasIsDeleted ? 'IsDeleted = 0' : null) : u.where;
    const ix = `UX_${short(t)}_${i + 1}`;
    sqlCons += `IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'${ix}' AND object_id = OBJECT_ID(N'${t.full}')) CREATE UNIQUE NONCLUSTERED INDEX [${ix}] ON ${q(t.full)} (${cs.map((x) => `[${x}]`).join(', ')})${where ? ` WHERE ${where}` : ''};\n`;
    leading.add(cs[0]); ixCount++;
  });
  (t.indexes || []).forEach((cs, i) => {
    const ix = `IX_${short(t)}_${i + 1}`;
    sqlCons += `IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'${ix}' AND object_id = OBJECT_ID(N'${t.full}')) CREATE NONCLUSTERED INDEX [${ix}] ON ${q(t.full)} (${cs.map((x) => `[${x}]`).join(', ')});\n`;
    leading.add(cs[0]); ixCount++;
  });
  for (const c of t.cols.filter((c) => c.fk && !['CreatedBy', 'UpdatedBy', 'TenantId'].includes(c.name) && !leading.has(c.name))) {
    const ix = `IX_${short(t)}_${c.name}`;
    sqlCons += `IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'${ix}' AND object_id = OBJECT_ID(N'${t.full}')) CREATE NONCLUSTERED INDEX [${ix}] ON ${q(t.full)} ([${c.name}]);\n`;
    ixCount++;
  }
  sqlCons += 'GO\n';
}

// ---------------------------------------------------------------- RLS (05-AUTHORIZATION §4)
let sqlRls = header('V004 row-level security: predicate functions + one security policy per schema');
sqlRls += `IF DATABASE_PRINCIPAL_ID(N'landbase_system') IS NULL CREATE ROLE landbase_system AUTHORIZATION dbo;
GO
IF DATABASE_PRINCIPAL_ID(N'landbase_runtime') IS NULL CREATE ROLE landbase_runtime AUTHORIZATION dbo;
GO
-- Cross-tenant bypass needs BOTH the session flag IsSystem = 1 AND membership of landbase_system (only the Worker login has it):
-- an application bug in the API cannot grant itself the bypass. No session context => no row (fail closed).
CREATE OR ALTER FUNCTION sec.fn_rls_tenant (@TenantId bigint)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN
    SELECT 1 AS ok
    WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)
       OR ( CAST(SESSION_CONTEXT(N'IsSystem') AS bit) = 1
            AND IS_ROLEMEMBER(N'landbase_system') = 1
            AND (SESSION_CONTEXT(N'TenantId') IS NULL OR @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)) );
GO
CREATE OR ALTER FUNCTION sec.fn_rls_tenant_le (@TenantId bigint, @LegalEntityId bigint)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN
    SELECT 1 AS ok
    WHERE ( @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)
            AND @LegalEntityId IN (SELECT TRY_CAST(s.value AS bigint)
                                   FROM STRING_SPLIT(CAST(SESSION_CONTEXT(N'LegalEntityIds') AS nvarchar(4000)), N',') s) )
       OR ( CAST(SESSION_CONTEXT(N'IsSystem') AS bit) = 1
            AND IS_ROLEMEMBER(N'landbase_system') = 1
            AND (SESSION_CONTEXT(N'TenantId') IS NULL OR @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)) );
GO
`;
const rlsTables = tables.filter((t) => t.kind !== 'sys' && t.rls !== false);
for (const schema of new Set(rlsTables.map((t) => t.schema))) {
  const preds = [];
  for (const t of rlsTables.filter((x) => x.schema === schema)) {
    const fn = t.kind === 'biz' ? 'sec.fn_rls_tenant_le(TenantId, LegalEntityId)' : 'sec.fn_rls_tenant(TenantId)';
    preds.push(`    ADD FILTER PREDICATE ${fn} ON ${q(t.full)}`,
               `    ADD BLOCK PREDICATE ${fn} ON ${q(t.full)} AFTER INSERT`,
               `    ADD BLOCK PREDICATE ${fn} ON ${q(t.full)} AFTER UPDATE`);
  }
  sqlRls += `IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'rls_${schema}' AND schema_id = SCHEMA_ID(N'sec')) DROP SECURITY POLICY sec.[rls_${schema}];
GO
CREATE SECURITY POLICY sec.[rls_${schema}]
${preds.join(',\n')}
WITH (STATE = ON, SCHEMABINDING = ON);
GO
`;
}
// Exemption list, used by the architecture test (every non-sys table must be covered or listed here).
sqlRls += `IF OBJECT_ID(N'sec.RlsExemption', N'U') IS NULL CREATE TABLE sec.RlsExemption (TableName nvarchar(256) NOT NULL PRIMARY KEY, Reason nvarchar(500) NOT NULL);
GO
DELETE FROM sec.RlsExemption;
${tables.filter((t) => t.rls === false).map((t) => `INSERT sec.RlsExemption (TableName, Reason) VALUES (N'${t.full}', N'${t.rlsReason.replace(/'/g, "''")}');`).join('\n')}
GO
`;

// ---------------------------------------------------------------- docs
let md = `# LANDBASE – Danh mục bảng (tự sinh)\n\n> Sinh từ \`database/model/landbase.model.mjs\`. Không sửa tay.\n\n`;
md += `**Tổng quan:** ${tables.length} bảng · ${fkCount} khóa ngoại · ${ixCount} unique/index · ${ckCount} CHECK · ${rlsTables.length} bảng có RLS\n`;
for (const mod of modules) {
  md += `\n## \`${mod.schema}\` – ${mod.title} (đợt ${mod.wave})\n`;
  for (const t of tables.filter((x) => x.module === mod)) {
    const rls = t.kind === 'sys' ? 'không (danh mục toàn cục)' : t.rls === false ? `miễn trừ – ${t.rlsReason}` : t.kind === 'biz' ? 'tenant + pháp nhân' : 'tenant';
    md += `\n### \`${t.full}\` <sub>${t.kind}</sub>\n${t.desc}. RLS: ${rls}.\n\n| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |\n|---|---|---|---|---|\n| Id | bigint identity | | | PK |\n`;
    for (const c of t.cols) {
      const ref = c.fk ? `→ \`${c.fk}\`` : c.enumValues ? c.enumValues.join(' · ') : c.logicalType === 'json' ? 'JSON' : '';
      md += `| ${c.name} | ${c.sqlType} | ${c.nullable ? '✓' : ''} | ${c.def ? c.def.replace(/\|/g, '\\|') : ''} | ${ref} |\n`;
    }
    const uq = (t.uniques || []).map((u) => (Array.isArray(u) ? `(${u.join(', ')})` : `(${u.cols.join(', ')})${u.where ? ` WHERE ${u.where}` : ''}`));
    if (uq.length) md += `\n**Unique:** ${uq.join('; ')}\n`;
    if (t.checks?.length) md += `\n**Check:** ${t.checks.map((c) => '`' + c.replace(/\|/g, '\\|') + '`').join('; ')}\n`;
  }
}

const outputs = [
  [join(migDir, 'V001__schemas.sql'), sqlSchemas],
  [join(migDir, 'V002__tables.sql'), sqlTables],
  [join(migDir, 'V003__constraints.sql'), sqlCons],
  [join(migDir, 'V004__rls.sql'), sqlRls],
  [join(docDir, 'database-tables.md'), md],
];
if (checkOnly) {
  const stale = outputs.filter(([p, c]) => !existsSync(p) || readFileSync(p, 'utf8') !== c).map(([p]) => p);
  if (stale.length) { console.error('Generated files are out of date (run node database/model/generate.mjs):\n' + stale.join('\n')); process.exit(1); }
  console.log('Generated files are up to date.');
} else {
  mkdirSync(migDir, { recursive: true });
  mkdirSync(docDir, { recursive: true });
  for (const [p, c] of outputs) writeFileSync(p, c);
  console.log(`OK: ${tables.length} tables, ${fkCount} FKs, ${ixCount} indexes, ${ckCount} checks, ${rlsTables.length} RLS tables`);
}
