-- Development fixture for the existing Resident Demo in DEMO-1801.
-- Dates are based on the first import. Running the seed again preserves the existing fixture.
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
        RAISE EXCEPTION 'This fixture is restricted to the local propflow database on loopback';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM property_assets."__EFMigrationsHistory"
        WHERE "MigrationId" = '20261210053108_AllowFlexibleParkingRentalMonths'
    ) THEN
        RAISE EXCEPTION 'Apply the parking rental and deposit migrations before seeding';
    END IF;
END $$;

SELECT pg_advisory_xact_lock(hashtextextended('parking-area:' || md5('propflow:parking-demo:v1:area')::uuid, 8));
SELECT EXISTS (SELECT 1 FROM property_assets.parking_areas
    WHERE id = md5('propflow:parking-demo:v1:area')::uuid AND name = 'Bãi DEMO - Quản lý ô đỗ') AS parking_demo_exists \gset

\if :parking_demo_exists
    \echo Parking demo already exists. Existing records preserved.
\else
CREATE TEMP TABLE parking_demo_context ON COMMIT DROP AS
WITH actors AS (
    SELECT role.code, assignment.user_id
    FROM administration.user_role_assignments assignment
    JOIN administration.roles role ON role.id = assignment.role_id AND role.is_active
    JOIN auth.users account ON account.id = assignment.user_id AND account.status = 'ACTIVE'
    WHERE role.code IN ('MANAGER', 'ADMIN')
), demo_resident AS (
    SELECT DISTINCT person.id, person.user_id, person.full_name, apartment.id AS apartment_id, apartment.unit_number
    FROM residents.residents person
    JOIN auth.users account ON account.id = person.user_id AND account.status = 'ACTIVE'
    JOIN residents.resident_apartments stay ON stay.resident_id = person.id AND stay.status = 'ACTIVE'
    JOIN apartments.apartment_units apartment ON apartment.id = stay.apartment_unit_id AND apartment.status = 'ACTIVE'
    WHERE person.resident_code = 'RES-0001' AND apartment.unit_number = 'DEMO-1801' AND person.status = 'ACTIVE'
      AND stay.start_date <= current_date AND (stay.end_date IS NULL OR stay.end_date >= current_date)
)
SELECT demo_resident.*, md5('propflow:parking-demo:v1:area')::uuid AS area_id,
    (SELECT user_id FROM actors WHERE code = 'MANAGER' ORDER BY user_id LIMIT 1) AS manager,
    (SELECT user_id FROM actors WHERE code = 'ADMIN' ORDER BY user_id LIMIT 1) AS investor,
    now() AS created, (current_date + time '09:00')::timestamptz AS day,
    (date_trunc('month', now()) + interval '1 month 14 days 9 hours') AS next_month_end
FROM demo_resident;

DO $$
BEGIN
    IF (SELECT count(*) FROM parking_demo_context WHERE manager IS NOT NULL AND investor IS NOT NULL) <> 1 THEN
        RAISE EXCEPTION 'Expected one active Resident Demo with an account, plus an active Manager and Admin';
    END IF;
    IF EXISTS (SELECT 1 FROM property_assets.parking_areas WHERE name = 'Bãi DEMO - Quản lý ô đỗ') THEN
        RAISE EXCEPTION 'An unrelated parking area already uses the demo name';
    END IF;
END $$;

CREATE TEMP TABLE parking_demo_spaces ON COMMIT DROP AS
SELECT c.area_id, x.*, md5('propflow:parking-demo:v1:space:' || x.n)::uuid AS space_id,
    'D-' || lpad(x.n::text, 2, '0') AS label,
    '[DEMO] ' || x.scenario || '. Ô được giữ 48 giờ kể từ lúc gửi yêu cầu.' AS terms
FROM parking_demo_context c CROSS JOIN (VALUES
    (1,  'AVAILABLE', 'SOLD',      true,  NULL::int, 120000000, NULL::int, 'Đã mua'),
    (2,  'AVAILABLE', 'RESERVED',  true,  1,           600000, NULL,      'Đang thuê tháng, đã gia hạn hai lần'),
    (3,  'AVAILABLE', 'RESERVED',  true,  12,         6000000, NULL,      'Đang thuê năm'),
    (4,  'AVAILABLE', 'RESERVED',  true,  1,           650000, NULL,      'Thuê tháng sắp hết hạn, đã có hóa đơn gia hạn'),
    (5,  'AVAILABLE', 'RESERVED',  true,  12,         6500000, NULL,      'Thuê năm sắp hết hạn, có thể đăng ký gia hạn'),
    (6,  'AVAILABLE', 'AVAILABLE', true,  1,           550000, NULL,      'Đã từng thuê, hợp đồng đã hết hạn'),
    (7,  'AVAILABLE', 'RESERVED',  true,  1,           700000, 200000,    'Giữ chỗ, chờ thanh toán tiền cọc'),
    (8,  'AVAILABLE', 'RESERVED',  true,  3,          1800000, 500000,    'Đã xác nhận cọc, chờ Chủ đầu tư tạo hợp đồng'),
    (9,  'AVAILABLE', 'AVAILABLE', true,  NULL,     110000000, 2000000,   'Đang mở bán'),
    (10, 'AVAILABLE', 'AVAILABLE', true,  6,          3300000, NULL,      'Đang mở thuê 6 tháng'),
    (11, 'MAINTENANCE','AVAILABLE',false, NULL,          NULL, NULL,      'Ô nội bộ đang bảo trì'),
    (12, 'AVAILABLE', 'AVAILABLE', false, NULL,          NULL, NULL,      'Chưa mở đăng ký'),
    (13, 'AVAILABLE', 'AVAILABLE', true,  1,           680000, 200000,    'Yêu cầu cũ hết hạn, đã chốt tiền cọc'),
    (14, 'AVAILABLE', 'AVAILABLE', true,  1,           680000, NULL,      'Yêu cầu cũ do cư dân hủy'),
    (15, 'AVAILABLE', 'AVAILABLE', true,  12,         7300000, NULL,      'Yêu cầu cũ bị Chủ đầu tư từ chối'),
    (16, 'AVAILABLE', 'RESERVED',  true,  3,          1600000, NULL,      'Đang thuê theo kỳ 3 tháng')
) x(n, operational_status, listing_status, open, months, price, deposit, scenario);

WITH shapes AS (
    SELECT n, jsonb_build_object('Id', space_id, 'Kind', 'SPACE', 'Label', label,
        'X', 100 + ((n - 1) % 8) * 120, 'Y', CASE WHEN n <= 8 THEN 100 ELSE 520 END,
        'Width', 105, 'Height', 175, 'Rotation', 0) AS shape
    FROM parking_demo_spaces
    UNION ALL
    SELECT 17, jsonb_build_object('Id', md5('propflow:parking-demo:v1:entrance')::uuid, 'Kind', 'ENTRANCE',
        'Label', 'Lối vào', 'X', 15, 'Y', 345, 'Width', 85, 'Height', 65, 'Rotation', 0)
    UNION ALL
    SELECT 18, jsonb_build_object('Id', md5('propflow:parking-demo:v1:exit')::uuid, 'Kind', 'EXIT',
        'Label', 'Lối ra', 'X', 1100, 'Y', 345, 'Width', 85, 'Height', 65, 'Rotation', 0)
), drawing AS (
    SELECT jsonb_build_object('Width', 1250, 'Height', 800, 'InfiniteCanvas', false,
        'Shapes', jsonb_agg(shape ORDER BY n)) AS body FROM shapes
)
INSERT INTO property_assets.parking_areas
    (id, name, version, draft_json, published_json, published_at, updated_at, updated_by)
SELECT c.area_id, 'Bãi DEMO - Quản lý ô đỗ', md5('propflow:parking-demo:v1:version')::uuid,
    drawing.body, drawing.body, c.created, c.created, c.manager
FROM parking_demo_context c CROSS JOIN drawing;

INSERT INTO property_assets.parking_spaces
    (id, area_id, status, archived, listing_status, price_vnd, is_for_sale, usage_months, deposit_vnd, terms)
SELECT space_id, area_id, operational_status, false, listing_status, price, open, months, deposit, terms
FROM parking_demo_spaces;

CREATE TEMP TABLE parking_demo_rights ON COMMIT DROP AS
SELECT s.*, c.id AS resident_id, c.user_id, c.full_name, c.apartment_id, c.unit_number, c.investor, c.created,
    md5('propflow:parking-demo:v1:right:' || s.n)::uuid AS right_id,
    p.status, p.opened_at, p.ends_at, p.renewals,
    CASE WHEN p.ends_at IS NOT NULL THEN p.ends_at - make_interval(months => s.months * (p.renewals + 1)) END AS starts_at,
    CASE WHEN p.status IN ('EXPIRED','CANCELLED','REJECTED') THEN c.day - interval '3 days'
         WHEN p.status = 'USAGE_ENDED' THEN p.ends_at END AS released_at
FROM parking_demo_context c
CROSS JOIN LATERAL (VALUES
    (1, 'SOLD',         c.day - interval '11 days', NULL::timestamptz, 0),
    (2, 'ACTIVE_USAGE', c.day - interval '5 days' - interval '2 months 3 days', c.day - interval '5 days' + interval '1 month', 2),
    (3, 'ACTIVE_USAGE', c.day - interval '6 months 3 days', c.day + interval '6 months', 0),
    (4, 'ACTIVE_USAGE', c.day - interval '1 month', c.day + interval '3 days', 0),
    (5, 'ACTIVE_USAGE', c.day - interval '1 year',  c.day + interval '6 days', 0),
    (6, 'USAGE_ENDED',  c.next_month_end - interval '6 months 3 days', c.next_month_end - interval '4 months', 1),
    (7, 'REQUESTED',    c.created - interval '2 hours', NULL, 0),
    (8, 'APPROVED',     c.created - interval '5 hours', NULL, 0),
    (13,'EXPIRED',      c.day - interval '5 days', NULL, 0),
    (14,'CANCELLED',    c.day - interval '4 days', NULL, 0),
    (15,'REJECTED',     c.day - interval '4 days', NULL, 0),
    (16,'ACTIVE_USAGE', c.day - interval '1 month 3 days', c.day + interval '2 months', 0)
) p(n, status, opened_at, ends_at, renewals)
JOIN parking_demo_spaces s ON s.n = p.n;

CREATE TEMP TABLE parking_demo_renewals ON COMMIT DROP AS
SELECT r.*, g.number, md5('propflow:parking-demo:v1:renewal:' || r.n || ':' || g.number)::uuid AS renewal_id,
    r.starts_at + make_interval(months => r.months * g.number) AS renewed_from,
    r.starts_at + make_interval(months => r.months * (g.number + 1)) AS renewed_until,
    CASE WHEN g.number <= r.renewals THEN 'PAID' ELSE 'PENDING' END AS renewal_status
FROM parking_demo_rights r
CROSS JOIN LATERAL generate_series(1, r.renewals + CASE WHEN r.n = 4 THEN 1 ELSE 0 END) g(number);

CREATE TEMP TABLE parking_demo_invoices ON COMMIT DROP AS
SELECT charges.*, md5('propflow:parking-demo:v1:invoice:' || charge_id || kind)::uuid AS invoice_id,
    prefix || '-' || replace(charge_id::text, '-', '') AS invoice_number
FROM (
    SELECT r.right_id AS charge_id, r.n, r.space_id, r.label, r.apartment_id, r.resident_id, r.user_id, r.full_name, r.unit_number, r.investor,
        CASE WHEN r.status = 'SOLD' THEN 'PARKING_PURCHASE' ELSE 'PARKING_USAGE' END AS kind,
        CASE WHEN r.status = 'SOLD' THEN 'BX' ELSE 'BU' END AS prefix,
        r.price AS amount, coalesce(r.starts_at, r.opened_at) AS issued_at,
        coalesce(r.starts_at, r.opened_at) + interval '2 days' AS due_at,
        coalesce(r.starts_at, r.opened_at) AS paid_at,
        CASE WHEN r.status = 'SOLD' THEN r.right_id END AS sale_id
    FROM parking_demo_rights r WHERE r.status IN ('SOLD','ACTIVE_USAGE','USAGE_ENDED')
    UNION ALL
    SELECT r.right_id, r.n, r.space_id, r.label, r.apartment_id, r.resident_id, r.user_id, r.full_name, r.unit_number, r.investor,
        'PARKING_DEPOSIT','BD',r.deposit,r.opened_at,r.opened_at + interval '2 days',
        CASE WHEN r.status IN ('APPROVED','EXPIRED') THEN r.opened_at + interval '1 hour' END,NULL::uuid
    FROM parking_demo_rights r WHERE r.deposit IS NOT NULL
    UNION ALL
    SELECT r.renewal_id, r.n, r.space_id, r.label, r.apartment_id, r.resident_id, r.user_id, r.full_name, r.unit_number, r.investor,
        'PARKING_USAGE','BU',r.price,r.renewed_from - interval '4 days',r.renewed_from,
        CASE WHEN r.renewal_status = 'PAID' THEN r.renewed_from - interval '2 days' END,NULL::uuid
    FROM parking_demo_renewals r
) charges;

INSERT INTO billing.invoices (id, invoice_number, apartment_unit_id, billing_period_start, billing_period_end, issue_date, due_date,
    subtotal, total_amount, status, note, issued_at, issued_by, created_by, updated_by, created_at, updated_at, invoice_type,
    source_parking_purchase_id, collection_closes_at)
SELECT invoice_id, invoice_number, apartment_id, issued_at::date, issued_at::date, issued_at::date, due_at::date, amount, amount,
    'ISSUED', '[DEMO] ' || label, issued_at, investor, investor, investor, issued_at, issued_at, kind, sale_id, due_at
FROM parking_demo_invoices;

INSERT INTO billing.invoice_items (id, invoice_id, fee_code_snapshot, fee_name_snapshot, calculation_method_code_snapshot,
    description, quantity, unit_rate, line_amount, created_at, unit_name)
SELECT md5('propflow:parking-demo:v1:item:' || invoice_id)::uuid, invoice_id, kind, '[DEMO] Ô ' || label, 'FIXED',
    '[DEMO] Dữ liệu kiểm thử bãi đỗ', 1, amount, amount, issued_at, 'khoản'
FROM parking_demo_invoices;

INSERT INTO billing.invoice_recipients (id, invoice_id, user_id, full_name, unit_number, area_m2, capacity, resident_id)
SELECT md5('propflow:parking-demo:v1:recipient:' || invoice_id)::uuid, invoice_id, user_id, full_name, unit_number, 0,
    CASE WHEN kind = 'PARKING_PURCHASE' THEN 'PARKING_BUYER' ELSE 'PARKING_USER' END, resident_id
FROM parking_demo_invoices;

INSERT INTO billing.invoice_status_history (id, invoice_id, from_status, to_status, reason, changed_by, changed_at)
SELECT md5('propflow:parking-demo:v1:issued:' || invoice_id)::uuid, invoice_id, 'DRAFT','ISSUED','[DEMO] Bãi đỗ',investor,issued_at
FROM parking_demo_invoices;

INSERT INTO payments.payments (id, payment_number, invoice_id, amount, payment_method_code, payment_date, note, status,
    submitted_by, confirmed_by, confirmed_at, created_at, updated_at)
SELECT md5('propflow:parking-demo:v1:payment:' || invoice_id)::uuid, 'DP-' || replace(invoice_id::text, '-', ''),
    invoice_id, amount, 'BANK_TRANSFER', paid_at, '[DEMO] Giao dịch mô phỏng', 'CONFIRMED', user_id, investor, paid_at, paid_at, paid_at
FROM parking_demo_invoices WHERE paid_at IS NOT NULL;

INSERT INTO property_assets.parking_purchases (id, area_id, space_id, space_label, buyer_user_id, resident_id, apartment_id,
    resident_name, price_vnd, status, created_at, updated_at, expires_at, released_at, sold_at, approved_by, signing_admin_id,
    invoice_id, contract_ready, reason, vehicle_verified, handed_over, vehicle_inside, payment_due_at, renewal_reminded_for,
    usage_ends_at, usage_months, usage_starts_at, deposit_closed_at, deposit_invoice_id, deposit_paid_vnd,
    deposit_refund_reference, deposit_refund_vnd, deposit_reminded_for, deposit_vnd, terms)
SELECT r.right_id, r.area_id, r.space_id, r.label, r.user_id, r.resident_id, r.apartment_id, r.full_name, r.price, r.status,
    r.opened_at, coalesce(r.released_at, initial.paid_at, deposit_payment.paid_at, r.opened_at),
    r.opened_at + interval '2 days', r.released_at, CASE WHEN r.status = 'SOLD' THEN initial.paid_at END,
    CASE WHEN r.status IN ('SOLD','ACTIVE_USAGE','USAGE_ENDED','APPROVED') THEN r.investor END,
    CASE WHEN r.status IN ('SOLD','ACTIVE_USAGE','USAGE_ENDED') THEN r.investor END,
    initial.invoice_id, false, CASE WHEN r.status IN ('EXPIRED','CANCELLED','REJECTED') THEN r.scenario END,
    false,false,false,initial.due_at,
    CASE WHEN r.status = 'ACTIVE_USAGE' THEN r.ends_at END,
    r.ends_at, r.months, r.starts_at,
    CASE WHEN r.status = 'EXPIRED' AND r.deposit IS NOT NULL THEN r.released_at END,
    deposit_payment.invoice_id, coalesce(CASE WHEN deposit_payment.paid_at IS NOT NULL THEN r.deposit END, 0),
    CASE WHEN r.status = 'EXPIRED' AND r.deposit IS NOT NULL THEN '[DEMO] Giữ cọc theo điều khoản hết hạn' END,
    CASE WHEN r.status = 'EXPIRED' AND r.deposit IS NOT NULL THEN 0 END,
    CASE WHEN r.deposit IS NOT NULL THEN r.opened_at + interval '2 days' END,r.deposit,r.terms
FROM parking_demo_rights r
LEFT JOIN parking_demo_invoices initial ON initial.charge_id = r.right_id AND initial.kind <> 'PARKING_DEPOSIT'
LEFT JOIN parking_demo_invoices deposit_payment ON deposit_payment.charge_id = r.right_id AND deposit_payment.kind = 'PARKING_DEPOSIT';

INSERT INTO property_assets.parking_usage_renewals (id, purchase_id, starts_at, ends_at, invoice_id, status)
SELECT r.renewal_id, r.right_id, r.renewed_from, r.renewed_until, i.invoice_id, r.renewal_status
FROM parking_demo_renewals r JOIN parking_demo_invoices i ON i.charge_id = r.renewal_id;

INSERT INTO property_assets.parking_actions (id, area_id, action, actor_id, at, space_id, note)
SELECT md5('propflow:parking-demo:v1:action:' || space_id)::uuid, s.area_id,
    CASE WHEN s.operational_status = 'MAINTENANCE' THEN 'SPACE_MAINTENANCE' ELSE 'PUBLISHED' END,
    c.manager, c.created, s.space_id, '[DEMO] ' || s.scenario
FROM parking_demo_spaces s CROSS JOIN parking_demo_context c;
INSERT INTO property_assets.parking_revisions (id, area_id, drawing_json, published_by, published_at)
SELECT md5('propflow:parking-demo:v1:revision')::uuid, a.id, a.published_json, c.manager, c.created
FROM property_assets.parking_areas a JOIN parking_demo_context c ON c.area_id = a.id;
\endif

COMMIT;

SELECT space_label, status, usage_months,
    to_char(usage_starts_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD/MM/YYYY') AS starts_on,
    to_char(usage_ends_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'DD/MM/YYYY') AS ends_on,
    (SELECT count(*) FROM property_assets.parking_usage_renewals r WHERE r.purchase_id = p.id AND r.status = 'PAID') AS completed_renewals
FROM property_assets.parking_purchases p WHERE area_id = md5('propflow:parking-demo:v1:area')::uuid
ORDER BY space_label;
