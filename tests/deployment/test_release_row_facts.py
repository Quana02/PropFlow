import hashlib
import importlib.util
import io
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import unittest
from unittest.mock import patch
import uuid

sys.dont_write_bytecode = True

spec = importlib.util.spec_from_file_location('release', Path(__file__).resolve().parents[2] / 'deploy/server/apply-registry-release.py')
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)


class StreamTests(unittest.TestCase):
    def process(self, rows, exit_code=0):
        class Process:
            stdin = io.BytesIO()
            stdout = io.BytesIO(rows)
            def wait(self): return exit_code
            def poll(self): return exit_code
        return Process()

    def test_empty_table(self):
        with patch.object(release.subprocess, 'Popen', return_value=self.process(b'')):
            self.assertEqual('0:' + hashlib.sha256(b'').hexdigest(), release.row_facts('SELECT NULL v WHERE false', ['fixture']))

    def test_stream_keeps_duplicate_rows(self):
        rows = (b'a' * 64 + b'\n') * 2
        with patch.object(release.subprocess, 'Popen', return_value=self.process(rows)):
            self.assertEqual('2:' + hashlib.sha256(rows).hexdigest(), release.row_facts('SELECT 1 v', ['fixture']))

    def test_windows_line_endings_have_the_same_fingerprint(self):
        with patch.object(release.subprocess, 'Popen', return_value=self.process(b'a' * 64 + b'\r\n')):
            self.assertEqual('1:' + hashlib.sha256(b'a' * 64 + b'\n').hexdigest(), release.row_facts('SELECT 1 v', ['fixture']))

    def test_invalid_or_partial_stream_fails_closed(self):
        for rows in (b'private data\n', b'a' * 64, b'a' * 64 + b'\nCOPY 1\n'):
            with self.subTest(rows=rows), patch.object(release.subprocess, 'Popen', return_value=self.process(rows)):
                with self.assertRaisesRegex(AssertionError, 'raw output withheld'):
                    release.row_facts('SELECT 1 v', ['fixture'])

    def test_query_failure_after_valid_rows_is_not_accepted(self):
        with patch.object(release.subprocess, 'Popen', return_value=self.process(b'a' * 64 + b'\n', 1)):
            with self.assertRaisesRegex(AssertionError, 'query failed'):
                release.row_facts('SELECT 1 v', ['fixture'])


@unittest.skipUnless(os.environ.get('PROPFLOW_RELEASE_POSTGRES_TEST') == '1', 'Owned PostgreSQL fixture opt-in')
class PostgreSqlTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if os.environ.get('PGHOST') not in ('localhost', '127.0.0.1', '::1') or os.environ.get('PGDATABASE') != 'propflow_test':
            raise RuntimeError('Require loopback propflow_test configuration')
        cls.psql = os.environ.get('PROPFLOW_TEST_PSQL') or shutil.which('psql')
        if not cls.psql: raise RuntimeError('PostgreSQL client required')
        cls.name = 'propflow_release_checksum_' + uuid.uuid4().hex
        cls.marker = 'propflow-test-owner:' + uuid.uuid4().hex
        cls.created = False
        cls.execute('SELECT 1', 'propflow_test')
        cls.execute('CREATE DATABASE "' + cls.name + '"', 'postgres')
        cls.created = True
        cls.addClassCleanup(cls.drop_owned)
        cls.execute('COMMENT ON DATABASE "' + cls.name + '" IS \'' + cls.marker + "'", 'postgres')
        cls.execute("CREATE TABLE payloads(id int, payload text, added text); INSERT INTO payloads SELECT i,repeat(md5(i::text),2048),'new' FROM generate_series(1,600) i;", cls.name)

    @classmethod
    def execute(cls, query, database):
        result = subprocess.run([cls.psql, '-XAtq', '-v', 'ON_ERROR_STOP=1', '-d', database], input=query, capture_output=True, text=True, timeout=120)
        if result.returncode: raise RuntimeError('Fixture SQL failed; raw output withheld')
        return result.stdout.strip()

    @classmethod
    def drop_owned(cls):
        if not cls.created: return
        if not re.fullmatch(r'propflow_release_checksum_[0-9a-f]{32}', cls.name): raise RuntimeError('Invalid owned fixture name')
        marker = cls.execute("SELECT shobj_description(oid,'pg_database') FROM pg_database WHERE datname='" + cls.name + "'", 'postgres')
        if marker != cls.marker: raise RuntimeError('Fixture ownership marker mismatch; refuse deletion')
        cls.execute('DROP DATABASE "' + cls.name + '" WITH (FORCE)', 'postgres')
        cls.created = False

    def facts(self, query):
        env = dict(os.environ, PGOPTIONS='-c default_transaction_read_only=on -c work_mem=1MB -c statement_timeout=120000')
        with patch.dict(os.environ, env, clear=True):
            return release.row_facts(query, [self.psql, '-XAtq', '-v', 'ON_ERROR_STOP=1', '-d', self.name])

    def test_large_payloads_are_order_independent(self):
        query = 'SELECT to_jsonb(t) v FROM payloads t'
        before = self.facts(query)
        self.assertTrue(before.startswith('600:'))
        self.assertEqual(before, self.facts(query + ' ORDER BY id DESC'))

    def test_changes_deletes_and_duplicates_are_detected(self):
        original = self.facts('SELECT to_jsonb(t) v FROM payloads t WHERE id<=3')
        for query in ("SELECT to_jsonb(t)||jsonb_build_object('payload','changed') v FROM payloads t WHERE id<=3",
                      'SELECT to_jsonb(t) v FROM payloads t WHERE id<=2',
                      'SELECT to_jsonb(t) v FROM payloads t WHERE id<=3 UNION ALL SELECT to_jsonb(t) v FROM payloads t WHERE id=1'):
            with self.subTest(query=query): self.assertNotEqual(original, self.facts(query))

    def test_approved_projection_and_unicode(self):
        before = self.facts("SELECT to_jsonb(t)-'added' v FROM payloads t WHERE id<=3")
        self.assertEqual(before, self.facts("SELECT (to_jsonb(t)||jsonb_build_object('added','đã cập nhật'))-'added' v FROM payloads t WHERE id<=3"))
        self.assertEqual(self.facts("SELECT jsonb_build_object('text','Cư dân 日本語') v"), self.facts("SELECT jsonb_build_object('text','Cư dân 日本語') v"))

    def test_sql_failure_is_not_an_empty_fingerprint(self):
        with self.assertRaisesRegex(AssertionError, 'query failed'):
            self.facts('SELECT missing_column v FROM payloads')

    def test_runtime_can_use_new_notice_and_renewal_tables_after_release_grants(self):
        role = 'propflow_notice_runtime_' + uuid.uuid4().hex
        setup = 'BEGIN; CREATE ROLE ' + release.quote(role) + ' NOLOGIN;'
        for table in release.NEW_TABLES:
            schema, name = table.split('.')
            setup += 'CREATE SCHEMA IF NOT EXISTS ' + release.quote(schema) + ';'
            setup += 'CREATE TABLE ' + release.quote(schema) + '.' + release.quote(name) + '(id int);'
        setup += release.runtime_grants(role)
        checked_tables = ('communication.apartment_notices', 'communication.apartment_notice_recipients',
                          'property_assets.parking_usage_renewals')
        for table in checked_tables:
            setup += "SELECT has_table_privilege('" + role + "','" + table + "','SELECT,INSERT,UPDATE,DELETE');"
        # Schema USAGE is part of the existing runtime baseline, separate from new-table grants.
        setup += 'GRANT USAGE ON SCHEMA communication,property_assets TO ' + release.quote(role) + ';SET LOCAL ROLE ' + release.quote(role) + ';'
        for table in checked_tables:
            setup += 'INSERT INTO ' + table + ' VALUES(1);UPDATE ' + table + ' SET id=2;SELECT count(*) FROM ' + table + ';DELETE FROM ' + table + ';'
        setup += 'ROLLBACK;'
        # The temporary role, tables and grants all roll back in the owned database.
        self.assertEqual(['t', 't', 't', '1', '1', '1'], self.execute(setup, self.name).splitlines())


if __name__ == '__main__': unittest.main()
