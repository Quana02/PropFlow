"""Deploy verified GHCR digests with backup, bounded schema changes and rollback.

Run only after the matching GitHub Actions verification has passed. Registry login,
if needed, belongs in a temporary DOCKER_CONFIG supplied by the owner, not this file.
"""
import argparse,datetime,hashlib,json,os,re,subprocess,time
from pathlib import Path

NEW_TABLES = (
    'auth.email_change_notice_outbox', 'property_assets.parking_purchases',
    'property_assets.parking_purchase_documents', 'billing.utility_reading_outbox',
    'communication.apartment_notices', 'communication.apartment_notice_recipients',
    'property_assets.parking_usage_renewals',
)
def run(args,data=None):
    p=subprocess.run(args,input=data,text=True,capture_output=True)
    if p.returncode:raise RuntimeError('Release command failed; inspect server privately without sharing raw output')
    return p.stdout.strip()
def digest(p):
    result=hashlib.sha256()
    with p.open('rb') as f:
        for block in iter(lambda:f.read(1024*1024),b''):result.update(block)
    return result.hexdigest()
def image(service):return json.loads(run(['docker','inspect','propflow-hosted-'+service+'-1']))[0]
def quote(value):return '"'+value.replace('"','""')+'"'

def runtime_grants(role='propflow_runtime'):
    return '\n'+'\n'.join('GRANT SELECT,INSERT,UPDATE,DELETE ON '+'.'.join(quote(part) for part in table.split('.'))+' TO '+quote(role)+';' for table in NEW_TABLES)
def sql(value):return run(['docker','exec','-i','propflow-hosted-db-1','psql','-XAt','-v','ON_ERROR_STOP=1','-U','propflow_owner','-d','propflow'],value)

def row_facts(select_sql, command):
    # Sort fixed-size row hashes in PostgreSQL, stream them into a multiset hash.
    # Never aggregate a whole table (including PDF/binary audit payloads) as JSON.
    query="COPY (SELECT encode(sha256(convert_to(v::text,'UTF8')),'hex') FROM ("+select_sql+") s ORDER BY 1) TO STDOUT;"
    process=subprocess.Popen(command,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL)
    count=0;checksum=hashlib.sha256()
    try:
        process.stdin.write(query.encode('utf-8'));process.stdin.close()
        while True:
            row=process.stdout.readline(66)
            if not row:break
            assert re.fullmatch(b'[0-9a-f]{64}\r?\n',row),'Invalid row checksum stream; raw output withheld'
            checksum.update(row[:64]+b'\n');count+=1
        assert process.wait()==0,'Row checksum query failed; raw output withheld'
        return str(count)+':'+checksum.hexdigest()
    finally:
        if process.poll() is None:process.kill();process.wait()
        process.stdout.close()

def main():
    parser=argparse.ArgumentParser();parser.add_argument('--commit',required=True);parser.add_argument('--api',required=True);parser.add_argument('--web',required=True);args=parser.parse_args()
    assert os.geteuid()==0,'Run with sudo';os.umask(0o077)
    assert re.fullmatch('[0-9a-f]{40}',args.commit),'Expected full immutable commit'
    for role in ('api','web'):
        assert re.fullmatch('ghcr.io/quana02/propflow-'+role+'@sha256:[0-9a-f]{64}',getattr(args,role)),'Unexpected registry/digest'
    base=Path('/home/ubuntu/propflow');secret=base/'secrets/api.production.json';env=base/'config/deployment.env'
    assert all(image(s)['State'].get('Health',{}).get('Status')=='healthy' for s in ('api','web','db','nginx'))
    old_images={s:image(s)['Image'] for s in ('api','web','db','nginx')};secret_hash=digest(secret);old_env=env.read_bytes()
    nginx=Path(next(m['Source'] for m in image('nginx')['Mounts'] if m['Destination']=='/etc/nginx/nginx.conf'));nginx_hash=digest(nginx)
    dc=['docker','compose','-p','propflow-hosted','--env-file',str(env)]
    for name in ('compose.yaml','compose.2gb.yaml','compose.restricted.yaml'):dc+=['-f',str(base/'release/deploy'/name)]
    dc+=['--profile','app']
    for role in ('api','web'):
        ref=getattr(args,role);run(['docker','pull',ref]);details=json.loads(run(['docker','image','inspect',ref]))[0]
        assert details['Os']=='linux' and details['Architecture']=='amd64'
        labels=details['Config'].get('Labels') or {};assert labels.get('org.opencontainers.image.revision')==args.commit
        assert labels.get('org.opencontainers.image.source')=='https://github.com/Quana02/PropFlow'
        assert labels.get('org.opencontainers.image.ref.name')=='main','Release must come from main'
    stamp=datetime.datetime.now(datetime.timezone.utc).strftime('%Y%m%dT%H%M%SZ')
    bundle=base/'incoming'/('ci-release-'+stamp);bundle.mkdir(mode=0o700)
    temporary=run(['docker','create',args.api])
    try:run(['docker','cp',temporary+':/release/.',str(bundle)])
    finally:run(['docker','rm',temporary])
    assert (bundle/'source-commit.txt').read_text().strip()==args.commit
    assert (bundle/'source-branch.txt').read_text().strip()=='main','Expected main release bundle'
    migration=bundle/'upgrade.sql';assert digest(migration)==(bundle/'upgrade.sql.sha256').read_text().split()[0]
    metadata=json.loads((bundle/'migrations.json').read_text());assert len(metadata)==6 and {m['schema'] for m in metadata}=={'auth','property_assets','billing','communication','remote_online_sign','ai_chatbot'}
    baselines={m['schema']:sql('SELECT max("MigrationId") FROM '+quote(m['schema'])+'."__EFMigrationsHistory";') for m in metadata}
    for m in metadata:assert baselines[m['schema']] in m.get('supportedBaselines',[m['prior'],m['current']]),'Unexpected migration baseline'
    communication_pending=baselines['communication']<'20261201095603_AddEmergencyCallAnswer'
    assert sql('SELECT count(*) FROM communication.emergency_calls WHERE "Status"<>\'ENDED\';')=='0','Wait until active emergency calls finish before deployment'
    exclusions={
        'auth.privileged_action_challenges':['target_email','profile_email'],
        'property_assets.parking_areas':['archived_at'],
        'property_assets.parking_spaces':['is_for_sale','usage_months','terms','deposit_vnd'],
        'property_assets.parking_purchases':['payment_due_at','renewal_reminded_for','usage_ends_at','usage_months','usage_starts_at',
            'deposit_closed_at','deposit_invoice_id','deposit_paid_vnd','deposit_refund_reference','deposit_refund_vnd',
            'deposit_reminded_for','deposit_vnd','terms'],
        'billing.invoices':['source_parking_purchase_id','collection_closes_at'],
        'remote_online_sign.contracts':['ParkingBuyerUserId'],
        'ai_chatbot.knowledge_revisions':['EditorState']}
    for table,fields in list(exclusions.items()):
        schema,name=table.split('.',1)
        exclusions[table]=[field for field in fields if sql("SELECT count(*) FROM information_schema.columns WHERE table_schema='"+schema+"' AND table_name='"+name+"' AND column_name='"+field+"';")=='0']
    def facts(expected=False):
        result={};tables=sql("SELECT schemaname||'.'||tablename FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') ORDER BY 1;").splitlines()
        for table in tables:
            schema,name=table.split('.',1);value='to_jsonb(t)';where=''
            for field in exclusions.get(table,[]):value+="-'"+field+"'"
            if table=='communication.emergency_calls' and expected and communication_pending:
                value='CASE WHEN t."Status"=\'CONNECTING\' AND t."ConnectedAt" IS NULL THEN to_jsonb(t)||jsonb_build_object(\'Status\',\'RINGING\',\'Revision\',t."Revision"+1,\'ResidentMediaConnected\',false,\'ManagerMediaConnected\',false) ELSE to_jsonb(t) END'
            for m in metadata:
                if schema==m['schema'] and name=='__EFMigrationsHistory':where=' WHERE t."MigrationId"<=\''+m['prior']+"'"
            command=['docker','exec','-i','-e','PGOPTIONS=-c default_transaction_read_only=on -c work_mem=4MB -c statement_timeout=120000 -c lock_timeout=5000',
                'propflow-hosted-db-1','psql','-XAtq','-v','ON_ERROR_STOP=1','-U','propflow_owner','-d','propflow']
            result[table]=row_facts('SELECT '+value+' v FROM '+quote(schema)+'.'+quote(name)+' t'+where,command)
        return result
    def healthy():
        for _ in range(90):
            if all(image(s)['State'].get('Health',{}).get('Status')=='healthy' for s in ('api','web')):return
            time.sleep(2)
        raise RuntimeError('API/Web unhealthy')
    def proxy():
        run(['docker','exec','propflow-hosted-nginx-1','nginx','-t']);run(['docker','exec','propflow-hosted-nginx-1','nginx','-s','reload'])
        for path,wanted in (('/login','200'),('/api/v1/auth/me','401'),('/api/v1/public/support-contacts','200'),('/api/v1/resident/parking-areas','401')):
            for _ in range(23):
                status=run(['curl','--silent','--show-error','--max-time','10','--resolve','propflow.id.vn:8443:127.0.0.1','--output','/dev/null','--write-out','%{http_code}','https://propflow.id.vn:8443'+path])
                if status==wanted:break
                time.sleep(2)
            else:raise RuntimeError('HTTPS smoke failed')
    tag='ci-'+args.commit[:12]+'-'+hashlib.sha256((args.api+args.web).encode()).hexdigest()[:10]
    for role in ('api','web'):run(['docker','tag',getattr(args,role),'propflow-'+role+':'+tag])
    backup=base/'backups'/('before-'+tag+'-'+stamp+'.dump');paused=False;migrated=False
    try:
        run(['docker','stop','--time','30','propflow-hosted-api-1']);paused=True
        with backup.open('xb') as f:p=subprocess.run(['docker','exec','propflow-hosted-db-1','pg_dump','-U','propflow_owner','-d','propflow','-Fc'],stdout=f,stderr=subprocess.PIPE)
        assert p.returncode==0 and backup.stat().st_size>0
        for flags in (['--list'],['--file','/dev/null']):
            with backup.open('rb') as f:p=subprocess.run(['docker','exec','-i','propflow-hosted-db-1','pg_restore']+flags,stdin=f,stdout=subprocess.DEVNULL,stderr=subprocess.PIPE)
            assert p.returncode==0,'Backup archive invalid'
        before=facts(expected=True)
        new_tables=NEW_TABLES
        grants=runtime_grants()
        run(['docker','exec','-i','propflow-hosted-db-1','psql','-X','-v','ON_ERROR_STOP=1','--single-transaction','-U','propflow_owner','-d','propflow'],migration.read_text()+grants);migrated=True
        after=facts();assert all(after.get(k)==v for k,v in before.items()),'Protected rows differ from approved migration projection'
        assert set(after)-set(before)<=set(new_tables),'Unexpected new tables'
        for table in new_tables:assert sql("SELECT has_table_privilege('propflow_runtime','"+table+"','SELECT,INSERT,UPDATE,DELETE');")=='t'
        for m in metadata:assert sql('SELECT max("MigrationId") FROM '+quote(m['schema'])+'."__EFMigrationsHistory";')==m['current']
        lines=old_env.decode().splitlines();assert sum(s.startswith('RELEASE_TAG=') for s in lines)==1
        env.write_text('\n'.join('RELEASE_TAG='+tag if s.startswith('RELEASE_TAG=') else s for s in lines)+'\n')
        run(dc+['config','--quiet']);run(dc+['up','-d','--no-build','--no-deps','api','web']);healthy();proxy()
        assert digest(secret)==secret_hash and digest(nginx)==nginx_hash
        assert all(image(s)['Image']==old_images[s] for s in ('db','nginx'))
        report=dict(status='PASS_VERIFIED_REGISTRY_RELEASE',sourceBranch='main',sourceCommit=args.commit,releaseTag=tag,registryImages={'api':args.api,'web':args.web},images={s:image(s)['Image'] for s in ('api','web')},backupName=backup.name,backupSha256=digest(backup),backupFullArchiveVerified=True,protectedTables=len(before),approvedEmergencyConversion=True,apiWebHealthy=True,secretsUnchanged=True,nginxUnchanged=True,dbNginxImagesUnchanged=True,databaseRestored=False)
        (base/'evidence'/('ci-release-'+stamp+'.json')).write_text(json.dumps(report,indent=2));print(json.dumps(report,indent=2))
    except BaseException:
        if paused:
            env.write_bytes(old_env);run(dc+['up','-d','--no-build','--no-deps','api','web']);healthy();proxy()
            print(json.dumps(dict(status='FAILED_PREVIOUS_IMAGES_RESTORED',additiveMigrationsRetained=migrated,databaseRestored=False)))
        raise

if __name__=='__main__':main()
