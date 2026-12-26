SET NOCOUNT ON; SET XACT_ABORT ON;
BEGIN TRAN;
DECLARE @map TABLE(src varchar(30), dst varchar(30), tgt bigint, title nvarchar(200));
INSERT @map(src,dst,title) VALUES ('CS-2612-QT1','CS-2612-GV1',N'Cua gạch Quảng Yên mở góp vốn'),('CS-2612-PH1','CS-2612-GV2',N'Cua thịt Long Bình mở góp vốn'),('CS-2612-KT1','CS-2612-GV3',N'Cua cốm Kim Sơn mở góp vốn');
DECLARE @sel nvarchar(max); DECLARE @src varchar(30),@dst varchar(30),@title nvarchar(200),@bid bigint,@nid bigint,@cols nvarchar(max),@sql nvarchar(max);
DECLARE cur CURSOR FOR SELECT src,dst,title FROM @map;
OPEN cur; FETCH NEXT FROM cur INTO @src,@dst,@title;
WHILE @@FETCH_STATUS=0
BEGIN
  IF NOT EXISTS (SELECT 1 FROM batch WHERE batch_code=@dst)
  BEGIN
    SELECT @bid=batch_id FROM batch WHERE batch_code=@src;
    SELECT @cols=STRING_AGG(QUOTENAME(name),',') FROM sys.columns WHERE object_id=OBJECT_ID('batch') AND is_identity=0 AND name NOT IN ('batch_code');
    SET @sql=N'INSERT batch(batch_code,'+@cols+N') SELECT @dst,'+@cols+N' FROM batch WHERE batch_id=@bid';
    EXEC sp_executesql @sql,N'@dst varchar(30),@bid bigint',@dst,@bid;
    SELECT @nid=batch_id FROM batch WHERE batch_code=@dst;
    UPDATE batch SET title=@title,status='Funding',funding_open_at=DATEADD(day,-6,SYSDATETIMEOFFSET()),funding_deadline=DATEADD(day,18,SYSDATETIMEOFFSET()),
      capital_closed_at=NULL,total_confirmed_capital=CAST(target_capital*0.35 AS bigint),stocked_at=NULL,harvest_started_at=NULL,early_liquidation_at=NULL,closed_at=NULL,
      selling_started_at=NULL,liquidation_started_at=NULL,awaiting_settlement_at=NULL,funded_quantity=NULL,expected_harvest_date=DATEADD(day,60,SYSDATETIME()),created_at=SYSDATETIMEOFFSET(),updated_at=SYSDATETIMEOFFSET()
      WHERE batch_id=@nid;
    SELECT @cols=STRING_AGG(QUOTENAME(name),','), @sel=STRING_AGG(CASE WHEN name='provider_account_no' THEN 'LEFT(provider_account_no,12)+@dst' WHEN name='holding_code' THEN 'LEFT(holding_code,6)+RIGHT(@dst,3)' ELSE QUOTENAME(name) END,',') FROM sys.columns WHERE object_id=OBJECT_ID('batch_record') AND is_identity=0 AND name NOT IN ('batch_id','legacy_id');
    SET @sql=N'INSERT batch_record(batch_id,'+@cols+N') SELECT @nid,'+@sel+N' FROM batch_record WHERE batch_id=@bid AND record_type IN (''Account'',''RemunerationTier'',''HoldingOperation'')';
    EXEC sp_executesql @sql,N'@nid bigint,@bid bigint,@dst varchar(30)',@nid,@bid,@dst;
    SELECT @cols=STRING_AGG(QUOTENAME(name),',') FROM sys.columns WHERE object_id=OBJECT_ID('offer_record') AND is_identity=0 AND name NOT IN ('batch_id','legacy_id');
    SET @sql=N'INSERT offer_record(batch_id,'+@cols+N') SELECT @nid,'+@cols+N' FROM offer_record WHERE batch_id=@bid';
    EXEC sp_executesql @sql,N'@nid bigint,@bid bigint',@nid,@bid;
  END
  FETCH NEXT FROM cur INTO @src,@dst,@title;
END
CLOSE cur; DEALLOCATE cur;
COMMIT;
SELECT batch_code,status,target_capital,total_confirmed_capital,funding_deadline FROM batch WHERE batch_code LIKE 'CS-2612-GV%';
