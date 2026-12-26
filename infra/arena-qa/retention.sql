-- The ingestion also prunes independently; this cleans even when idle.
create extension if not exists pg_cron;
select cron.schedule('arena-qa-retention','17 3 * * *',
  $$delete from arena_qa.report where received_at < now()-interval '7 days'$$);
