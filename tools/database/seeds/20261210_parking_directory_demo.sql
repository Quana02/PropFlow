-- Extra local fixtures for the parking resident directory and its second page.
-- Accounts are disabled. Payments are synthetic confirmations with no delivery events.
\set ON_ERROR_STOP on
\encoding UTF8
BEGIN;
SET LOCAL TIME ZONE 'Asia/Ho_Chi_Minh';
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '45s';

DO $$
BEGIN
    IF current_database() <> 'propflow' OR inet_server_addr() IS NULL
        OR NOT (inet_server_addr() <<= inet '127.0.0.0/8' OR inet_server_addr() = inet '::1') THEN
        RAISE EXCEPTION 'Run only in the local propflow database on loopback';
    END IF;
END $$;
SELECT pg_advisory_xact_lock(hashtextextended('propflow:parking-directory-demo:v1', 8));

CREATE TEMP TABLE directory_demo_lots ON COMMIT DROP AS
SELECT number, name, md5('propflow:parking-directory-demo:v1:area:' || number)::uuid AS area_id
FROM (VALUES (1, 'Bãi DEMO - Hầm Đông'), (2, 'Bãi DEMO - Hầm Tây')) lot(number, name);

DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM property_assets.parking_areas a JOIN directory_demo_lots l ON a.id = l.area_id OR a.name = l.name
        WHERE a.id <> l.area_id OR a.name <> l.name
    ) THEN RAISE EXCEPTION 'A fixture ID or name conflicts with an existing parking area'; END IF;
    IF (SELECT count(*) FROM property_assets.parking_areas a JOIN directory_demo_lots l ON l.area_id = a.id) = 1 THEN
        RAISE EXCEPTION 'The directory fixture is partial. Existing records were preserved';
    END IF;
END $$;

SELECT (count(*) = 2) AS directory_demo_exists
FROM property_assets.parking_areas a JOIN directory_demo_lots l ON l.area_id = a.id \gset

\if :directory_demo_exists
    \echo Parking directory demo already exists. Existing records preserved.
\else
CREATE TEMP TABLE directory_demo_context ON COMMIT DROP AS
WITH staff AS (
    SELECT role.code, assignment.user_id
    FROM administration.user_role_assignments assignment
    JOIN administration.roles role ON role.id = assignment.role_id AND role.is_active
    JOIN auth.users account ON account.id = assignment.user_id AND account.status = 'ACTIVE'
    WHERE role.code IN ('MANAGER', 'ADMIN')
)
SELECT (SELECT user_id FROM staff WHERE code = 'MANAGER' ORDER BY user_id LIMIT 1) AS manager,
    (SELECT user_id FROM staff WHERE code = 'ADMIN' ORDER BY user_id LIMIT 1) AS investor,
    (SELECT id FROM administration.roles WHERE code = 'RESIDENT' AND is_active) AS resident_role,
    apartment_unit_type_id AS unit_type, now() AS imported_at, (current_date + time '09:00')::timestamptz AS day
FROM apartments.apartment_units WHERE unit_number = 'DEMO-1801' AND status = 'ACTIVE';

DO $$
BEGIN
    IF (SELECT count(*) FROM directory_demo_context WHERE manager IS NOT NULL AND investor IS NOT NULL AND resident_role IS NOT NULL) <> 1 THEN
        RAISE EXCEPTION 'Expected active Manager, Admin, Resident role and the DEMO-1801 unit';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM property_assets."__EFMigrationsHistory"
        WHERE "MigrationId" = '20261210053108_AllowFlexibleParkingRentalMonths'
    ) THEN RAISE EXCEPTION 'Apply the parking rental migrations before seeding'; END IF;
END $$;

CREATE TEMP TABLE directory_demo_people ON COMMIT DROP AS
SELECT person.n, person.name AS full_name,
    'DEMO-PARK-' || lpad(n::text, 2, '0') AS resident_code,
    'DEMO-P' || (200 + n)::text AS unit_number,
    'demo.parking.' || lpad(n::text, 2, '0') AS username,
    md5('propflow:parking-directory-demo:v1:resident:' || n)::uuid AS resident_id,
    md5('propflow:parking-directory-demo:v1:user:' || n)::uuid AS user_id,
    md5('propflow:parking-directory-demo:v1:apartment:' || n)::uuid AS apartment_id,
    c.*
FROM directory_demo_context c CROSS JOIN (VALUES
    (1,'Nguyễn Minh An'), (2,'Trần Thùy Anh'), (3,'Lê Quốc Bảo'), (4,'Phạm Khánh Chi'),
    (5,'Võ Minh Châu'), (6,'Bùi Quốc Dũng'), (7,'Đỗ Ngọc Duyên'), (8,'Nguyễn Hải Đăng'),
    (9,'Lê Minh Đức'), (10,'Phan Thu Hà'), (11,'Vũ Minh Hải'), (12,'Trần Quang Hân'),
    (13,'Đặng Thu Hiền'), (14,'Lý Quốc Hưng'), (15,'Đoàn Hoàng Linh'), (16,'Ngô Anh Mai'),
    (17,'Nguyễn Khánh Minh'), (18,'Lê Ánh Ngọc'), (19,'Phạm Thảo Nhi'), (20,'Võ Gia Phúc'),
    (21,'Bùi Thanh Tâm'), (22,'Trần Minh Thư'), (23,'Phan Nhật Vy'), (24,'Đỗ Hải Yến')
) person(n, name);

INSERT INTO auth.users (id, username, password_hash, display_name, status, created_at, updated_at, created_by, updated_by)
SELECT user_id, username,
    replace(encode(decode('0100000002000186a000000010', 'hex') || uuid_send(gen_random_uuid())
        || uuid_send(gen_random_uuid()) || uuid_send(gen_random_uuid()), 'base64'), chr(10), ''),
    full_name, 'DISABLED', imported_at, imported_at, investor, investor
FROM directory_demo_people;

INSERT INTO administration.user_role_assignments (id, user_id, role_id, assigned_by, assigned_at)
SELECT md5('propflow:parking-directory-demo:v1:role:' || n)::uuid, user_id, resident_role, investor, imported_at
FROM directory_demo_people;

INSERT INTO apartments.apartment_units (id, unit_number, floor_number, usable_area_m2, description, status,
    created_by, updated_by, created_at, updated_at, apartment_unit_type_id)
SELECT apartment_id, unit_number, 2 + ((n - 1) / 8), 54 + (n % 8), '[DEMO] Tra cứu cư dân sử dụng ô đỗ', 'ACTIVE',
    manager, manager, imported_at, imported_at, unit_type
FROM directory_demo_people;

INSERT INTO residents.residents (id, user_id, resident_code, full_name, status, note, created_by, updated_by, created_at, updated_at)
SELECT resident_id, user_id, resident_code, full_name, 'ACTIVE', '[DEMO] Hồ sơ bãi đỗ mô phỏng',
    manager, manager, imported_at, imported_at FROM directory_demo_people;

INSERT INTO residents.resident_apartments (id, resident_id, apartment_unit_id, household_role, start_date, status,
    note, created_by, updated_by, created_at, updated_at, residency_type)
SELECT md5('propflow:parking-directory-demo:v1:stay:' || n)::uuid, resident_id, apartment_id, 'HOUSEHOLD_HEAD',
    (day - interval '3 years')::date, 'ACTIVE', '[DEMO] Cư trú mô phỏng',
    manager, manager, imported_at, imported_at, 'AUTHORIZED_OCCUPANT'
FROM directory_demo_people;

CREATE TEMP TABLE directory_demo_spaces ON COMMIT DROP AS
SELECT lot.area_id, lot.number AS lot_number, n,
    md5('propflow:parking-directory-demo:v1:space:' || n)::uuid AS space_id,
    CASE WHEN lot.number = 1 THEN 'E-' ELSE 'W-' END || lpad(((n - 1) % 18 + 1)::text, 2, '0') AS label,
    CASE WHEN n IN (2, 9, 17, 21, 30) OR n >= 34 THEN NULL
         WHEN n % 5 = 0 THEN 12 WHEN n % 3 = 0 THEN 3 ELSE 1 END AS months,
    CASE WHEN n IN (2, 9, 17, 21, 30) THEN 90000000 + n * 500000
         WHEN n % 5 = 0 THEN 6000000 WHEN n % 3 = 0 THEN 1650000 ELSE 550000 + n * 5000 END AS price,
    CASE WHEN n > 28 THEN NULL WHEN n IN (2, 9, 17, 21) THEN 'SOLD'
         WHEN n IN (7, 14, 22, 26, 28) THEN 'USAGE_ENDED' ELSE 'ACTIVE_USAGE' END AS right_status
FROM generate_series(1, 36) AS series(n)
JOIN directory_demo_lots lot ON lot.number = 1 + ((n - 1) / 18);

WITH shapes AS (
    SELECT area_id, n, jsonb_build_object('Id', space_id, 'Kind', 'SPACE', 'Label', label,
        'X', 100 + ((n - 1) % 9) * 120, 'Y', CASE WHEN (n - 1) % 18 < 9 THEN 100 ELSE 490 END,
        'Width', 105, 'Height', 175, 'Rotation', 0) AS shape FROM directory_demo_spaces
    UNION ALL
    SELECT area_id, 37, jsonb_build_object('Id', md5('propflow:parking-directory-demo:v1:entry:' || number)::uuid,
        'Kind', 'ENTRANCE', 'Label', 'Lối vào', 'X', 15, 'Y', 330, 'Width', 85, 'Height', 65, 'Rotation', 0)
    FROM directory_demo_lots
    UNION ALL
    SELECT area_id, 38, jsonb_build_object('Id', md5('propflow:parking-directory-demo:v1:exit:' || number)::uuid,
        'Kind', 'EXIT', 'Label', 'Lối ra', 'X', 1190, 'Y', 330, 'Width', 85, 'Height', 65, 'Rotation', 0)
    FROM directory_demo_lots
), drawings AS (
    SELECT area_id, jsonb_build_object('Width', 1320, 'Height', 760, 'InfiniteCanvas', false,
        'Shapes', jsonb_agg(shape ORDER BY n)) AS diagram FROM shapes GROUP BY area_id
)
INSERT INTO property_assets.parking_areas (id, name, version, draft_json, published_json, published_at, updated_at, updated_by)
SELECT lot.area_id, lot.name, md5('propflow:parking-directory-demo:v1:version:' || lot.number)::uuid, drawing.diagram,
    drawing.diagram, c.imported_at, c.imported_at, c.manager
FROM directory_demo_lots lot JOIN drawings drawing USING (area_id) CROSS JOIN directory_demo_context c;

INSERT INTO property_assets.parking_spaces (id, area_id, status, archived, listing_status, price_vnd, is_for_sale, usage_months, terms)
SELECT space_id, area_id, CASE WHEN n IN (34, 36) THEN 'MAINTENANCE' ELSE 'AVAILABLE' END, false,
    CASE right_status WHEN 'SOLD' THEN 'SOLD' WHEN 'ACTIVE_USAGE' THEN 'RESERVED' ELSE 'AVAILABLE' END,
    CASE WHEN n < 34 THEN price END, n < 34, months, '[DEMO] Ô đỗ dùng cho danh sách cư dân mô phỏng.'
FROM directory_demo_spaces;

CREATE TEMP TABLE directory_demo_rights ON COMMIT DROP AS
WITH records AS (
    SELECT s.n, s.area_id, s.space_id, s.label, s.price, s.months, s.right_status, p.resident_id, p.user_id, p.apartment_id,
        p.full_name, p.unit_number, p.investor, p.day,
        CASE WHEN s.right_status = 'SOLD' THEN NULL
             WHEN s.right_status = 'USAGE_ENDED' THEN p.day - make_interval(days => 14 + s.n)
             WHEN s.n IN (3, 5, 8, 19, 20, 27) THEN p.day + make_interval(days => 2 + s.n % 5)
             ELSE p.day + make_interval(days => 9 + s.n % 15) END AS ends_at,
        CASE WHEN s.n IN (1, 7, 8, 10, 18, 25, 26) THEN 1 ELSE 0 END AS paid_renewals,
        md5('propflow:parking-directory-demo:v1:right:' || s.n)::uuid AS right_id
    FROM directory_demo_spaces s JOIN directory_demo_people p
        ON p.n = CASE WHEN s.n <= 24 THEN s.n WHEN s.n IN (25,26) THEN 1 WHEN s.n=27 THEN 8 ELSE 5 END
    WHERE s.right_status IS NOT NULL
)
SELECT records.*, CASE WHEN ends_at IS NULL THEN day - make_interval(days => n + 12)
    ELSE ends_at - make_interval(months => months * (paid_renewals + 1)) END AS begins_at
FROM records;

CREATE TEMP TABLE directory_demo_renewals ON COMMIT DROP AS
SELECT right_id, n, begins_at + make_interval(months => months * period) AS starts_at,
    begins_at + make_interval(months => months * (period + 1)) AS ends_at,
    CASE WHEN period <= paid_renewals THEN 'PAID' ELSE 'PENDING' END AS status,
    md5('propflow:parking-directory-demo:v1:renewal:' || n || ':' || period)::uuid AS renewal_id
FROM directory_demo_rights CROSS JOIN LATERAL
    generate_series(1, paid_renewals + CASE WHEN n = 27 THEN 1 ELSE 0 END) periods(period);

CREATE TEMP TABLE directory_demo_bills ON COMMIT DROP AS
SELECT charges.*, md5('propflow:parking-directory-demo:v1:bill:' || charge_id)::uuid AS invoice_id,
    CASE WHEN kind = 'PARKING_PURCHASE' THEN 'BX-' ELSE 'BU-' END || replace(charge_id::text, '-', '') AS invoice_number
FROM (
    SELECT right_id AS charge_id, n, CASE WHEN right_status='SOLD' THEN 'PARKING_PURCHASE' ELSE 'PARKING_USAGE' END AS kind,
        begins_at AS issue_time, begins_at + interval '2 days' AS due_time, begins_at AS paid_time
    FROM directory_demo_rights
    UNION ALL
    SELECT renewal_id, n, 'PARKING_USAGE', starts_at - interval '7 days', starts_at,
        CASE WHEN status='PAID' THEN starts_at - interval '2 days' END
    FROM directory_demo_renewals
) charges;

INSERT INTO billing.invoices (id, invoice_number, apartment_unit_id, billing_period_start, billing_period_end, issue_date, due_date,
    subtotal, total_amount, status, note, issued_at, issued_by, created_by, updated_by, created_at, updated_at, invoice_type,
    source_parking_purchase_id, collection_closes_at)
SELECT b.invoice_id, b.invoice_number, r.apartment_id, b.issue_time::date, b.issue_time::date, b.issue_time::date, b.due_time::date,
    r.price, r.price, 'ISSUED', '[DEMO] Ô ' || r.label, b.issue_time, r.investor, r.investor, r.investor, b.issue_time, b.issue_time,
    b.kind, CASE WHEN b.kind = 'PARKING_PURCHASE' THEN r.right_id END, b.due_time
FROM directory_demo_bills b JOIN directory_demo_rights r USING (n);

INSERT INTO billing.invoice_items (id, invoice_id, fee_code_snapshot, fee_name_snapshot, calculation_method_code_snapshot,
    description, quantity, unit_rate, line_amount, created_at, unit_name)
SELECT md5('propflow:parking-directory-demo:v1:item:' || b.invoice_id)::uuid, b.invoice_id, b.kind, '[DEMO] Ô ' || r.label,
    'FIXED', '[DEMO] Bãi đỗ mô phỏng', 1, r.price, r.price, b.issue_time, 'khoản'
FROM directory_demo_bills b JOIN directory_demo_rights r USING (n);

INSERT INTO billing.invoice_recipients (id, invoice_id, user_id, full_name, unit_number, area_m2, capacity, resident_id)
SELECT md5('propflow:parking-directory-demo:v1:recipient:' || b.invoice_id)::uuid, b.invoice_id,
    r.user_id, r.full_name, r.unit_number, 54 + ((substring(r.unit_number from '[0-9]+$')::int - 200) % 8),
    CASE WHEN b.kind='PARKING_PURCHASE' THEN 'PARKING_BUYER' ELSE 'PARKING_USER' END, r.resident_id
FROM directory_demo_bills b JOIN directory_demo_rights r USING (n);

INSERT INTO billing.invoice_status_history (id, invoice_id, from_status, to_status, reason, changed_by, changed_at)
SELECT md5('propflow:parking-directory-demo:v1:issued:' || b.invoice_id)::uuid, b.invoice_id,
    'DRAFT', 'ISSUED', '[DEMO] Bãi đỗ mô phỏng', r.investor, b.issue_time
FROM directory_demo_bills b JOIN directory_demo_rights r USING (n);

INSERT INTO payments.payments (id, payment_number, invoice_id, amount, payment_method_code, payment_date, note, status,
    submitted_by, confirmed_by, confirmed_at, created_at, updated_at)
SELECT md5('propflow:parking-directory-demo:v1:payment:' || b.invoice_id)::uuid, 'DP-' || replace(b.invoice_id::text, '-', ''),
    b.invoice_id, r.price, 'BANK_TRANSFER', b.paid_time, '[DEMO] Giao dịch mô phỏng', 'CONFIRMED',
    r.user_id, r.investor, b.paid_time, b.paid_time, b.paid_time
FROM directory_demo_bills b JOIN directory_demo_rights r USING (n) WHERE b.paid_time IS NOT NULL;

INSERT INTO property_assets.parking_purchases (id, area_id, space_id, space_label, buyer_user_id, resident_id, apartment_id,
    resident_name, price_vnd, status, created_at, updated_at, expires_at, released_at, sold_at, approved_by, signing_admin_id,
    invoice_id, contract_ready, vehicle_verified, handed_over, vehicle_inside, payment_due_at, renewal_reminded_for,
    usage_ends_at, usage_months, usage_starts_at, deposit_paid_vnd, terms)
SELECT r.right_id, r.area_id, r.space_id, r.label, r.user_id, r.resident_id, r.apartment_id, r.full_name, r.price, r.right_status,
    r.begins_at - interval '1 day', coalesce(CASE WHEN r.right_status='USAGE_ENDED' THEN r.ends_at END, b.paid_time),
    b.due_time, CASE WHEN r.right_status='USAGE_ENDED' THEN r.ends_at END,
    CASE WHEN r.right_status='SOLD' THEN r.begins_at END, r.investor, r.investor,
    b.invoice_id, false, false, false, false, b.due_time, CASE WHEN r.right_status='ACTIVE_USAGE' THEN r.ends_at END,
    r.ends_at, r.months, CASE WHEN r.months IS NOT NULL THEN r.begins_at END, 0,
    '[DEMO] Hồ sơ sử dụng ô đỗ mô phỏng.'
FROM directory_demo_rights r JOIN directory_demo_bills b ON b.charge_id = r.right_id;

INSERT INTO property_assets.parking_usage_renewals (id, purchase_id, starts_at, ends_at, invoice_id, status)
SELECT r.renewal_id, r.right_id, r.starts_at, r.ends_at, b.invoice_id, r.status
FROM directory_demo_renewals r JOIN directory_demo_bills b ON b.charge_id = r.renewal_id;

INSERT INTO property_assets.parking_revisions (id, area_id, drawing_json, published_by, published_at)
SELECT md5('propflow:parking-directory-demo:v1:revision:' || l.number)::uuid, a.id, a.published_json, c.manager, c.imported_at
FROM property_assets.parking_areas a JOIN directory_demo_lots l ON l.area_id = a.id CROSS JOIN directory_demo_context c;
\endif

SELECT l.name, count(DISTINCT s.id) AS demo_spaces, count(DISTINCT p.resident_id) AS residents, count(DISTINCT p.id) AS records
FROM directory_demo_lots l
JOIN property_assets.parking_spaces s ON s.area_id = l.area_id
LEFT JOIN property_assets.parking_purchases p ON p.space_id = s.id
GROUP BY l.number, l.name ORDER BY l.number;

COMMIT;
