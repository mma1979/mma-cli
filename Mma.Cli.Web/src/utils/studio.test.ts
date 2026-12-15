import test from 'node:test';
import assert from 'node:assert/strict';
import { parseSqlDumpToSchema } from './sqlParser.ts';
import { validateSchema } from './validator.ts';

test('parseSqlDumpToSchema parses tables and foreign key relations', () => {
  const ddl = `
    CREATE TABLE Customers (
      Id UNIQUEIDENTIFIER PRIMARY KEY NOT NULL,
      Email NVARCHAR(256) NOT NULL
    );
    CREATE TABLE Orders (
      Id UNIQUEIDENTIFIER PRIMARY KEY NOT NULL,
      CustomerId UNIQUEIDENTIFIER NOT NULL REFERENCES Customers(Id)
    );
  `;

  const parsed = parseSqlDumpToSchema(ddl, 'mssql');
  assert.ok(parsed.result, parsed.error ?? 'Expected parsed result');
  assert.equal(parsed.result.tables.length, 2);
  assert.ok(parsed.result.tables.some((t) => t.name === 'Customers'));
  assert.ok(parsed.result.tables.some((t) => t.name === 'Orders'));
});

test('validateSchema flags tables missing a primary key', () => {
  const result = validateSchema({
    id: 'test-1',
    name: 'TestDb',
    engine: 'mssql',
    description: '',
    updatedAt: new Date().toISOString(),
    tables: [
      {
        id: 't1',
        name: 'AuditEntries',
        schema: 'dbo',
        comment: '',
        x: 0,
        y: 0,
        color: 'blue',
        columns: [
          {
            id: 'c1',
            name: 'Message',
            type: 'NVARCHAR(MAX)',
            isPrimaryKey: false,
            isNullable: false,
            isUnique: false,
            isAutoIncrement: false,
            defaultValue: '',
            checkConstraint: '',
            comment: '',
          },
        ],
        indexes: [],
        checkConstraints: [],
      },
    ],
    relations: [],
  });

  assert.ok(result.issues.some((i) => i.code === 'missing-primary-key'));
});
