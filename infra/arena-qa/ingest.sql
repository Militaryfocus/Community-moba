-- Dedicated Arena Rubezha QA Supabase PROJECT only. Never apply to MOBLG.
begin;
create schema if not exists arena_qa;
revoke all on schema arena_qa from public, anon, authenticated;
grant usage on schema arena_qa to service_role;
create table if not exists arena_qa.report (
  run_id uuid not null,
  sequence integer not null check (sequence between 1 and 1000000),
  received_at timestamptz not null default now(),
  build_version text not null check (build_version ~ '^0\.1\.[0-9]{1,10}$'),
  scope text not null check (scope in ('boot','gameplay','stress')),
  payload jsonb not null check (jsonb_typeof(payload)='object' and octet_length(payload::text)<=8192),
  primary key (run_id,sequence)
);
alter table arena_qa.report enable row level security;
revoke all on arena_qa.report from public, anon, authenticated;
grant select,insert,delete on arena_qa.report to service_role;
create index if not exists report_received_idx on arena_qa.report(received_at);
create or replace function public.arena_qa_ingest_v1(p_run uuid,p_sequence integer,p_payload jsonb)
returns boolean language plpgsql security invoker
set search_path = pg_catalog, arena_qa
as $$
declare v_version text; v_scope text;
begin
  if p_sequence is null or p_sequence not between 1 and 1000000
     or p_run is null or jsonb_typeof(p_payload) is distinct from 'object'
     or octet_length(p_payload::text)>8192 then return false; end if;
  v_version:=p_payload->>'version'; v_scope:=p_payload->>'scope';
  if v_version is null or v_version !~ '^0\.1\.[0-9]{1,10}$'
     or v_scope is null or v_scope not in ('boot','gameplay','stress')
     or p_payload->>'run' is distinct from p_run::text
     or p_payload->>'sequence' is distinct from p_sequence::text then return false; end if;
  -- A nonblocking per-project gate prevents concurrent bypass of the hard quotas.
  if not pg_try_advisory_xact_lock(781393102) then return false; end if;
  if exists(select 1 from arena_qa.report where run_id=p_run and sequence=p_sequence) then return true; end if;
  delete from arena_qa.report where received_at < now()-interval '7 days';
  if (select count(*) from arena_qa.report where received_at>=now()-interval '1 day')>=1500
     or (select count(*) from arena_qa.report where run_id=p_run and received_at>=now()-interval '1 day')>=180
     or (select count(*) from arena_qa.report)>=10500 then return false; end if;
  insert into arena_qa.report(run_id,sequence,build_version,scope,payload)
  values(p_run,p_sequence,v_version,v_scope,p_payload);
  return true;
end;
$$;
revoke all on function public.arena_qa_ingest_v1(uuid,integer,jsonb) from public,anon,authenticated;
grant execute on function public.arena_qa_ingest_v1(uuid,integer,jsonb) to service_role;
commit;
