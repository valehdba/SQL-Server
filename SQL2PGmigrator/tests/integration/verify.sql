-- Every row of the result must be true; the block raises on the first failed check.
DO $$
DECLARE
    a public.alltypes;
    n bigint;
BEGIN
    SELECT * INTO a FROM public.alltypes WHERE id = 1;
    ASSERT a.c_tiny = 255 AND a.c_small = -32768 AND a.c_big = -9223372036854775808, 'integers';
    ASSERT a.c_dec = 1234567890123456789012345678.0123456789, 'decimal(38,10)';
    ASSERT a.c_money = -922337203685477.5808 AND a.c_smallmoney = 214748.3647, 'money';
    ASSERT a.c_float = 1.7976931348623157e308 AND a.c_real = 3.4e38::real, 'float';
    ASSERT a.c_date = '0001-01-01' AND a.c_dt = '9999-12-31 23:59:59.997', 'date/datetime';
    ASSERT a.c_dt2 = '9999-12-31 23:59:59.999999' AND a.c_sdt = '2079-06-06 23:59', 'datetime2';
    ASSERT a.c_dto = '2024-03-05 06:20:30.123456+00', 'datetimeoffset';
    ASSERT a.c_time = '23:59:59.999999', 'time';
    ASSERT a.c_char = 'ab' AND a.c_nchar = 'ə', 'char';
    ASSERT a.c_varchar = E'tab\tnl\ncr\rbs\\ \\N \\.', 'escaping';
    ASSERT a.c_nvarchar = repeat('ə🚀', 100000), 'large unicode';
    ASSERT a.c_bin = '\x00ff0000' AND a.c_varbin = convert_to(repeat('A', 100000), 'UTF8') AND a.c_image = ''::bytea, 'binary';
    ASSERT octet_length(a.c_rv) = 8, 'rowversion';
    ASSERT a.c_uuid = '6f9619ff-8b86-d011-b42d-00c04fc964ff', 'uuid';
    ASSERT a.c_xml::text = '<a b="1">t</a>' AND a.c_variant = '42' AND a.c_hier = '/1/2/', 'xml/variant/hierarchyid';
    ASSERT a.c_geo = 'SRID=4326;POINT (49.8 40.4)', 'geography';
    ASSERT (SELECT num_nulls(c_tiny, c_dec, c_nvarchar, c_varbin, c_geo, c_dto) FROM public.alltypes WHERE id = 2) = 6, 'nulls';

    ASSERT (SELECT fullname FROM public.customers WHERE customerid = 1) = 'Əli Vəliyev 🚀', 'unicode';
    ASSERT (SELECT fullname IS NULL AND NOT isactive FROM public.customers WHERE customerid = 2), 'null/bit';
    ASSERT (SELECT amount = 400000000000000.5807 AND total = 800000000000001.1614 FROM sales.orders WHERE orderid = 1000), 'computed';
    ASSERT (SELECT "select" = 1 AND "order]by" = '\N' AND "ünvan" = '' FROM public."weird ""name"" table"), 'identifiers';

    SELECT count(*) INTO n FROM pg_constraint WHERE contype = 'f' AND convalidated;
    ASSERT n = 2, format('foreign keys: %s', n);
    ASSERT (SELECT count(*) FROM pg_constraint WHERE contype = 'c' AND conname = 'ck_orders_amount') = 1, 'check';
    ASSERT (SELECT indexdef FROM pg_indexes WHERE indexname = 'ix_orders_customer') LIKE '%customerid DESC) INCLUDE (amount) WHERE%', 'index';
    ASSERT (SELECT count(*) FROM information_schema.columns WHERE table_name = 'customers' AND column_default IS NOT NULL) = 3, 'defaults';

    -- Identity sequences continue after the last value used by SQL Server. nextval() consumes a value; every reload must reset it.
    ASSERT nextval(pg_get_serial_sequence('public.customers', 'customerid')) > 3, 'identity last_value';
    ASSERT nextval(pg_get_serial_sequence('sales.orders', 'orderid')) >= 1010, 'identity increment';
    ASSERT nextval(pg_get_serial_sequence('public.emptyidentity', 'id')) = 10, 'identity empty table';
    ASSERT nextval(pg_get_serial_sequence('public.down', 'id')) <= -3, 'identity descending';
END $$;
