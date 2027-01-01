-- SmartLabKit: tables, indexes and keys of smartlab_db, generated from AppDbContext with
--   dotnet ef dbcontext script -p SmartLab.DAL -s SmartLab.API
-- Run on an EMPTY PostgreSQL 16+ database, then 02_check_constraints.sql and 03_reference_data.sql.
CREATE EXTENSION IF NOT EXISTS citext;


CREATE TABLE component_categories (
    category_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    category_name character varying(100) NOT NULL,
    description character varying(255),
    CONSTRAINT component_categories_pkey PRIMARY KEY (category_id)
);


CREATE TABLE lab_rooms (
    room_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    room_code character varying(20) NOT NULL,
    room_name character varying(100) NOT NULL,
    status character varying(20) NOT NULL DEFAULT ('Active'::character varying),
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT lab_rooms_pkey PRIMARY KEY (room_id)
);


CREATE TABLE permissions (
    permission_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    permission_code character varying(100) NOT NULL,
    permission_name character varying(100) NOT NULL,
    module character varying(50) NOT NULL,
    CONSTRAINT permissions_pkey PRIMARY KEY (permission_id)
);


CREATE TABLE roles (
    role_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    role_name character varying(50) NOT NULL,
    description character varying(255),
    CONSTRAINT roles_pkey PRIMARY KEY (role_id)
);


CREATE TABLE semesters (
    semester_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    semester_code character varying(10) NOT NULL,
    term character varying(10) NOT NULL,
    year integer NOT NULL,
    start_date date NOT NULL,
    end_date date NOT NULL,
    is_active boolean NOT NULL DEFAULT TRUE,
    CONSTRAINT semesters_pkey PRIMARY KEY (semester_id)
);


CREATE TABLE system_settings (
    setting_key character varying(100) NOT NULL,
    setting_value character varying(500) NOT NULL,
    description text,
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT system_settings_pkey PRIMARY KEY (setting_key)
);


CREATE TABLE users (
    user_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    username character varying(50) NOT NULL,
    email citext NOT NULL,
    password_hash character varying(255) NOT NULL,
    full_name character varying(100) NOT NULL,
    phone_number character varying(15),
    avatar_url character varying(500),
    is_active boolean NOT NULL DEFAULT TRUE,
    last_login_at timestamp with time zone,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    token_version integer NOT NULL DEFAULT 0,
    must_change_password boolean NOT NULL DEFAULT FALSE,
    CONSTRAINT users_pkey PRIMARY KEY (user_id)
);


CREATE TABLE components (
    component_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    category_id uuid NOT NULL,
    component_code character varying(50) NOT NULL,
    component_name character varying(150) NOT NULL,
    manufacturer character varying(100),
    description text,
    datasheet_url character varying(500),
    is_active boolean NOT NULL DEFAULT TRUE,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    tracking_type character varying(20) NOT NULL DEFAULT ('REUSABLE'::character varying),
    datasheet_storage_key character varying(255),
    min_stock integer,
    unit character varying(20) NOT NULL DEFAULT ('cái'::character varying),
    short_code character varying(30),
    CONSTRAINT components_pkey PRIMARY KEY (component_id),
    CONSTRAINT components_category_id_fkey FOREIGN KEY (category_id) REFERENCES component_categories (category_id)
);
COMMENT ON COLUMN components.short_code IS 'Short search code made from the name, like drug abbreviations (e.g. CBNDDA-DHT22); generated when the component is created, editable';


CREATE TABLE courses (
    course_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    course_code character varying(20) NOT NULL,
    course_name character varying(150) NOT NULL,
    credits integer NOT NULL,
    description text,
    is_active boolean NOT NULL DEFAULT TRUE,
    room_id uuid,
    CONSTRAINT courses_pkey PRIMARY KEY (course_id),
    CONSTRAINT courses_room_id_fkey FOREIGN KEY (room_id) REFERENCES lab_rooms (room_id)
);
COMMENT ON COLUMN courses.room_id IS 'Lab that serves the course: projects of its classes borrow only from this lab';


CREATE TABLE storage_cabinets (
    cabinet_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    cabinet_code character varying(20) NOT NULL,
    cabinet_name character varying(100) NOT NULL,
    location character varying(255),
    status character varying(20) NOT NULL DEFAULT ('Active'::character varying),
    room_id uuid NOT NULL,
    tracking_type character varying(20),
    CONSTRAINT storage_cabinets_pkey PRIMARY KEY (cabinet_id),
    CONSTRAINT storage_cabinets_room_id_fkey FOREIGN KEY (room_id) REFERENCES lab_rooms (room_id)
);
COMMENT ON COLUMN storage_cabinets.tracking_type IS 'Kind of component the cabinet is for; a stock receipt puts each line into the cabinet of its lab with the same tracking type. NULL = any kind';


CREATE TABLE role_permissions (
    role_id uuid NOT NULL,
    permission_id uuid NOT NULL,
    CONSTRAINT role_permissions_pkey PRIMARY KEY (role_id, permission_id),
    CONSTRAINT role_permissions_permission_id_fkey FOREIGN KEY (permission_id) REFERENCES permissions (permission_id) ON DELETE CASCADE,
    CONSTRAINT role_permissions_role_id_fkey FOREIGN KEY (role_id) REFERENCES roles (role_id) ON DELETE CASCADE
);


CREATE TABLE audit_logs (
    audit_log_id bigint GENERATED ALWAYS AS IDENTITY,
    user_id uuid,
    action character varying(50) NOT NULL,
    entity_name character varying(100) NOT NULL,
    entity_id character varying(50),
    old_value jsonb,
    new_value jsonb,
    ip_address character varying(45),
    user_agent character varying(500),
    is_success boolean NOT NULL DEFAULT TRUE,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT audit_logs_pkey PRIMARY KEY (audit_log_id),
    CONSTRAINT audit_logs_user_id_fkey FOREIGN KEY (user_id) REFERENCES users (user_id) ON DELETE SET NULL
);


CREATE TABLE instructor_profiles (
    instructor_profile_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    user_id uuid NOT NULL,
    instructor_code character varying(20) NOT NULL,
    academic_title character varying(50),
    CONSTRAINT instructor_profiles_pkey PRIMARY KEY (instructor_profile_id),
    CONSTRAINT instructor_profiles_user_id_fkey FOREIGN KEY (user_id) REFERENCES users (user_id) ON DELETE CASCADE
);


CREATE TABLE lab_room_staff (
    room_id uuid NOT NULL,
    user_id uuid NOT NULL,
    assigned_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT lab_room_staff_pkey PRIMARY KEY (room_id, user_id),
    CONSTRAINT lab_room_staff_room_id_fkey FOREIGN KEY (room_id) REFERENCES lab_rooms (room_id),
    CONSTRAINT lab_room_staff_user_id_fkey FOREIGN KEY (user_id) REFERENCES users (user_id)
);


CREATE TABLE notifications (
    notification_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    user_id uuid NOT NULL,
    title character varying(300) NOT NULL,
    ref_type character varying(50),
    ref_id uuid,
    is_read boolean NOT NULL DEFAULT FALSE,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    read_at timestamp with time zone,
    CONSTRAINT notifications_pkey PRIMARY KEY (notification_id),
    CONSTRAINT notifications_user_id_fkey FOREIGN KEY (user_id) REFERENCES users (user_id) ON DELETE CASCADE
);


CREATE TABLE stock_receipts (
    receipt_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    receipt_code character varying(30) NOT NULL,
    supplier_name character varying(150) NOT NULL,
    received_at timestamp with time zone NOT NULL DEFAULT (now()),
    created_by uuid NOT NULL,
    total_amount numeric(18,2) NOT NULL,
    note text,
    status character varying(20) NOT NULL DEFAULT ('Completed'::character varying),
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    cancelled_at timestamp with time zone,
    cancelled_by uuid,
    cancel_reason character varying(255),
    invoice_url character varying(500),
    invoice_storage_key character varying(255),
    invoice_number character varying(50),
    updated_at timestamp with time zone,
    updated_by uuid,
    invoice_date timestamp with time zone,
    CONSTRAINT stock_receipts_pkey PRIMARY KEY (receipt_id),
    CONSTRAINT stock_receipts_cancelled_by_fkey FOREIGN KEY (cancelled_by) REFERENCES users (user_id),
    CONSTRAINT stock_receipts_created_by_fkey FOREIGN KEY (created_by) REFERENCES users (user_id),
    CONSTRAINT stock_receipts_updated_by_fkey FOREIGN KEY (updated_by) REFERENCES users (user_id)
);


CREATE TABLE student_profiles (
    student_profile_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    user_id uuid NOT NULL,
    student_code character varying(20) NOT NULL,
    major character varying(100),
    cohort character varying(10),
    CONSTRAINT student_profiles_pkey PRIMARY KEY (student_profile_id),
    CONSTRAINT student_profiles_user_id_fkey FOREIGN KEY (user_id) REFERENCES users (user_id) ON DELETE CASCADE
);


CREATE TABLE user_roles (
    user_id uuid NOT NULL,
    role_id uuid NOT NULL,
    assigned_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT user_roles_pkey PRIMARY KEY (user_id, role_id),
    CONSTRAINT user_roles_role_id_fkey FOREIGN KEY (role_id) REFERENCES roles (role_id) ON DELETE CASCADE,
    CONSTRAINT user_roles_user_id_fkey FOREIGN KEY (user_id) REFERENCES users (user_id) ON DELETE CASCADE
);


CREATE TABLE verification_codes (
    verification_code_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    user_id uuid NOT NULL,
    purpose character varying(30) NOT NULL,
    code_hash character varying(255) NOT NULL,
    attempt_count integer NOT NULL DEFAULT 0,
    expires_at timestamp with time zone NOT NULL,
    used_at timestamp with time zone,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT verification_codes_pkey PRIMARY KEY (verification_code_id),
    CONSTRAINT verification_codes_user_id_fkey FOREIGN KEY (user_id) REFERENCES users (user_id) ON DELETE CASCADE
);


CREATE TABLE component_images (
    image_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    component_id uuid NOT NULL,
    image_url character varying(500) NOT NULL,
    image_type character varying(20) NOT NULL,
    is_primary boolean NOT NULL DEFAULT FALSE,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    storage_key character varying(255),
    CONSTRAINT component_images_pkey PRIMARY KEY (image_id),
    CONSTRAINT component_images_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id) ON DELETE CASCADE
);


CREATE TABLE component_specs (
    spec_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    component_id uuid NOT NULL,
    spec_key character varying(100) NOT NULL,
    spec_value character varying(255) NOT NULL,
    unit character varying(20),
    CONSTRAINT component_specs_pkey PRIMARY KEY (spec_id),
    CONSTRAINT component_specs_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id) ON DELETE CASCADE
);


CREATE TABLE component_tutorials (
    tutorial_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    component_id uuid NOT NULL,
    title character varying(200) NOT NULL,
    content text NOT NULL,
    video_url character varying(500),
    author_id uuid NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT component_tutorials_pkey PRIMARY KEY (tutorial_id),
    CONSTRAINT component_tutorials_author_id_fkey FOREIGN KEY (author_id) REFERENCES users (user_id),
    CONSTRAINT component_tutorials_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id) ON DELETE CASCADE
);


CREATE TABLE lab_room_components (
    room_id uuid NOT NULL,
    component_id uuid NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT lab_room_components_pkey PRIMARY KEY (room_id, component_id),
    CONSTRAINT lab_room_components_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id) ON DELETE CASCADE,
    CONSTRAINT lab_room_components_room_id_fkey FOREIGN KEY (room_id) REFERENCES lab_rooms (room_id) ON DELETE CASCADE
);


CREATE TABLE consumable_stocks (
    component_id uuid NOT NULL,
    cabinet_id uuid NOT NULL,
    quantity integer NOT NULL DEFAULT 0,
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT consumable_stocks_pkey PRIMARY KEY (component_id, cabinet_id),
    CONSTRAINT consumable_stocks_cabinet_id_fkey FOREIGN KEY (cabinet_id) REFERENCES storage_cabinets (cabinet_id),
    CONSTRAINT consumable_stocks_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id)
);


CREATE TABLE inventory_audits (
    audit_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    cabinet_id uuid,
    room_id uuid,
    tracking_type character varying(30),
    category_id uuid,
    auditor_id uuid NOT NULL,
    audit_date timestamp with time zone NOT NULL DEFAULT (now()),
    status character varying(20) NOT NULL DEFAULT ('InProgress'::character varying),
    note text,
    submitted_at timestamp with time zone,
    reviewed_by uuid,
    reviewed_at timestamp with time zone,
    review_note text,
    draft jsonb,
    draft_saved_at timestamp with time zone,
    CONSTRAINT inventory_audits_pkey PRIMARY KEY (audit_id),
    CONSTRAINT inventory_audits_auditor_id_fkey FOREIGN KEY (auditor_id) REFERENCES users (user_id),
    CONSTRAINT inventory_audits_cabinet_id_fkey FOREIGN KEY (cabinet_id) REFERENCES storage_cabinets (cabinet_id),
    CONSTRAINT inventory_audits_room_id_fkey FOREIGN KEY (room_id) REFERENCES lab_rooms (room_id),
    CONSTRAINT inventory_audits_category_id_fkey FOREIGN KEY (category_id) REFERENCES component_categories (category_id) ON DELETE SET NULL,
    CONSTRAINT inventory_audits_reviewed_by_fkey FOREIGN KEY (reviewed_by) REFERENCES users (user_id)
);
COMMENT ON COLUMN inventory_audits.review_note IS 'Why the reviewer sent the count back (recount), or a note on approval';
COMMENT ON COLUMN inventory_audits.draft IS 'Counting saved halfway while InProgress: counted lines (component, quantity) and units ticked missing; cleared on submit';
COMMENT ON COLUMN inventory_audits.draft_saved_at IS 'When the draft was last saved';


CREATE TABLE classes (
    class_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    class_code character varying(20) NOT NULL,
    course_id uuid NOT NULL,
    semester_id uuid NOT NULL,
    instructor_id uuid,
    max_students integer NOT NULL DEFAULT 30,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    min_team_size integer,
    max_team_size integer,
    team_formation_deadline timestamp with time zone,
    CONSTRAINT classes_pkey PRIMARY KEY (class_id),
    CONSTRAINT classes_course_id_fkey FOREIGN KEY (course_id) REFERENCES courses (course_id),
    CONSTRAINT classes_instructor_id_fkey FOREIGN KEY (instructor_id) REFERENCES instructor_profiles (instructor_profile_id),
    CONSTRAINT classes_semester_id_fkey FOREIGN KEY (semester_id) REFERENCES semesters (semester_id)
);


CREATE TABLE stock_receipt_items (
    receipt_item_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    receipt_id uuid NOT NULL,
    component_id uuid NOT NULL,
    cabinet_id uuid NOT NULL,
    quantity integer NOT NULL,
    unit_price numeric(18,2) NOT NULL,
    sub_total numeric(18,2) NOT NULL,
    document_quantity integer NOT NULL,
    CONSTRAINT stock_receipt_items_pkey PRIMARY KEY (receipt_item_id),
    CONSTRAINT stock_receipt_items_cabinet_id_fkey FOREIGN KEY (cabinet_id) REFERENCES storage_cabinets (cabinet_id),
    CONSTRAINT stock_receipt_items_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id),
    CONSTRAINT stock_receipt_items_receipt_id_fkey FOREIGN KEY (receipt_id) REFERENCES stock_receipts (receipt_id) ON DELETE CASCADE
);


CREATE TABLE inventory_audit_counts (
    audit_id uuid NOT NULL,
    component_id uuid NOT NULL,
    system_quantity integer NOT NULL,
    counted_quantity integer NOT NULL,
    CONSTRAINT inventory_audit_counts_pkey PRIMARY KEY (audit_id, component_id),
    CONSTRAINT inventory_audit_counts_audit_id_fkey FOREIGN KEY (audit_id) REFERENCES inventory_audits (audit_id) ON DELETE CASCADE,
    CONSTRAINT inventory_audit_counts_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id)
);
COMMENT ON TABLE inventory_audit_counts IS 'Consumable counts submitted for review; system_quantity is the stock when the count was submitted';


CREATE TABLE inventory_audit_extras (
    extra_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    audit_id uuid NOT NULL,
    item_code character varying(50),
    component_id uuid,
    receipt_id uuid,
    note character varying(500),
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT inventory_audit_extras_pkey PRIMARY KEY (extra_id),
    CONSTRAINT inventory_audit_extras_audit_id_fkey FOREIGN KEY (audit_id) REFERENCES inventory_audits (audit_id) ON DELETE CASCADE,
    CONSTRAINT inventory_audit_extras_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id),
    CONSTRAINT inventory_audit_extras_receipt_id_fkey FOREIGN KEY (receipt_id) REFERENCES stock_receipts (receipt_id) ON DELETE SET NULL
);


CREATE TABLE class_students (
    class_id uuid NOT NULL,
    student_id uuid NOT NULL,
    enrolled_at timestamp with time zone NOT NULL DEFAULT (now()),
    status character varying(20) NOT NULL DEFAULT ('Studying'::character varying),
    CONSTRAINT class_students_pkey PRIMARY KEY (class_id, student_id),
    CONSTRAINT class_students_class_id_fkey FOREIGN KEY (class_id) REFERENCES classes (class_id) ON DELETE CASCADE,
    CONSTRAINT class_students_student_id_fkey FOREIGN KEY (student_id) REFERENCES student_profiles (student_profile_id) ON DELETE CASCADE
);


CREATE TABLE teams (
    team_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    class_id uuid NOT NULL,
    leader_id uuid NOT NULL,
    team_name character varying(100) NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    pending_leader_id uuid,
    leader_transfer_requested_at timestamp with time zone,
    CONSTRAINT teams_pkey PRIMARY KEY (team_id),
    CONSTRAINT teams_class_id_fkey FOREIGN KEY (class_id) REFERENCES classes (class_id) ON DELETE CASCADE,
    CONSTRAINT teams_leader_id_fkey FOREIGN KEY (leader_id) REFERENCES student_profiles (student_profile_id),
    CONSTRAINT teams_pending_leader_id_fkey FOREIGN KEY (pending_leader_id) REFERENCES student_profiles (student_profile_id) ON DELETE SET NULL
);


CREATE TABLE component_items (
    item_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    component_id uuid NOT NULL,
    cabinet_id uuid NOT NULL,
    serial_number character varying(100),
    status character varying(20) NOT NULL DEFAULT ('Available'::character varying),
    condition character varying(255),
    imported_at timestamp with time zone NOT NULL DEFAULT (now()),
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    purchase_price numeric(12,2),
    hardware_version character varying(50),
    warranty_expires_at timestamp with time zone,
    note character varying(255),
    receipt_item_id uuid,
    item_code character varying(60) NOT NULL,
    CONSTRAINT component_items_pkey PRIMARY KEY (item_id),
    CONSTRAINT component_items_cabinet_id_fkey FOREIGN KEY (cabinet_id) REFERENCES storage_cabinets (cabinet_id),
    CONSTRAINT component_items_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id),
    CONSTRAINT component_items_receipt_item_id_fkey FOREIGN KEY (receipt_item_id) REFERENCES stock_receipt_items (receipt_item_id)
);


CREATE TABLE projects (
    project_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    title character varying(200) NOT NULL,
    description text,
    owner_id uuid NOT NULL,
    class_id uuid,
    github_url character varying(500),
    slide_url character varying(500),
    demo_video_url character varying(500),
    status character varying(20) NOT NULL DEFAULT ('Draft'::character varying),
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    team_id uuid,
    submitted_at timestamp with time zone,
    reviewed_by uuid,
    reviewed_at timestamp with time zone,
    review_comment character varying(500),
    final_status character varying(20),
    final_submitted_at timestamp with time zone,
    final_reviewed_by uuid,
    final_reviewed_at timestamp with time zone,
    final_comment character varying(500),
    report_url character varying(500),
    report_storage_key character varying(255),
    source_code_url character varying(500),
    source_code_storage_key character varying(255),
    CONSTRAINT projects_pkey PRIMARY KEY (project_id),
    CONSTRAINT projects_class_id_fkey FOREIGN KEY (class_id) REFERENCES classes (class_id) ON DELETE SET NULL,
    CONSTRAINT projects_final_reviewed_by_fkey FOREIGN KEY (final_reviewed_by) REFERENCES users (user_id),
    CONSTRAINT projects_owner_id_fkey FOREIGN KEY (owner_id) REFERENCES users (user_id),
    CONSTRAINT projects_reviewed_by_fkey FOREIGN KEY (reviewed_by) REFERENCES users (user_id),
    CONSTRAINT projects_team_id_fkey FOREIGN KEY (team_id) REFERENCES teams (team_id) ON DELETE SET NULL
);


CREATE TABLE team_members (
    team_id uuid NOT NULL,
    student_id uuid NOT NULL,
    status character varying(20) NOT NULL DEFAULT ('Pending'::character varying),
    invited_at timestamp with time zone NOT NULL DEFAULT (now()),
    responded_at timestamp with time zone,
    CONSTRAINT team_members_pkey PRIMARY KEY (team_id, student_id),
    CONSTRAINT team_members_student_id_fkey FOREIGN KEY (student_id) REFERENCES student_profiles (student_profile_id) ON DELETE CASCADE,
    CONSTRAINT team_members_team_id_fkey FOREIGN KEY (team_id) REFERENCES teams (team_id) ON DELETE CASCADE
);


CREATE TABLE inventory_audit_missing_items (
    audit_id uuid NOT NULL,
    item_id uuid NOT NULL,
    CONSTRAINT inventory_audit_missing_items_pkey PRIMARY KEY (audit_id, item_id),
    CONSTRAINT inventory_audit_missing_items_audit_id_fkey FOREIGN KEY (audit_id) REFERENCES inventory_audits (audit_id) ON DELETE CASCADE,
    CONSTRAINT inventory_audit_missing_items_item_id_fkey FOREIGN KEY (item_id) REFERENCES component_items (item_id)
);
COMMENT ON TABLE inventory_audit_missing_items IS 'Units reported missing in a submitted count; they become Lost only when the count is approved';


CREATE TABLE borrow_requests (
    borrow_request_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    request_code character varying(30) NOT NULL,
    requester_id uuid NOT NULL,
    class_id uuid,
    project_id uuid,
    purpose character varying(500) NOT NULL,
    status character varying(20) NOT NULL DEFAULT ('Pending'::character varying),
    request_date timestamp with time zone NOT NULL DEFAULT (now()),
    approved_at timestamp with time zone,
    borrow_date timestamp with time zone,
    due_date timestamp with time zone NOT NULL,
    returned_at timestamp with time zone,
    reject_reason character varying(500),
    room_id uuid NOT NULL,
    reviewed_by uuid,
    reviewed_at timestamp with time zone,
    review_comment character varying(255),
    CONSTRAINT borrow_requests_pkey PRIMARY KEY (borrow_request_id),
    CONSTRAINT borrow_requests_class_id_fkey FOREIGN KEY (class_id) REFERENCES classes (class_id),
    CONSTRAINT borrow_requests_project_id_fkey FOREIGN KEY (project_id) REFERENCES projects (project_id),
    CONSTRAINT borrow_requests_requester_id_fkey FOREIGN KEY (requester_id) REFERENCES users (user_id),
    CONSTRAINT borrow_requests_reviewed_by_fkey FOREIGN KEY (reviewed_by) REFERENCES users (user_id),
    CONSTRAINT borrow_requests_room_id_fkey FOREIGN KEY (room_id) REFERENCES lab_rooms (room_id)
);


CREATE TABLE project_components (
    project_id uuid NOT NULL,
    component_id uuid NOT NULL,
    quantity integer NOT NULL DEFAULT 1,
    note character varying(255),
    CONSTRAINT project_components_pkey PRIMARY KEY (project_id, component_id),
    CONSTRAINT project_components_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id),
    CONSTRAINT project_components_project_id_fkey FOREIGN KEY (project_id) REFERENCES projects (project_id) ON DELETE CASCADE
);


CREATE TABLE project_self_supplied_items (
    item_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    project_id uuid NOT NULL,
    item_name character varying(200) NOT NULL,
    quantity integer NOT NULL DEFAULT 1,
    note character varying(255),
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT project_self_supplied_items_pkey PRIMARY KEY (item_id),
    CONSTRAINT project_self_supplied_items_project_id_fkey FOREIGN KEY (project_id) REFERENCES projects (project_id) ON DELETE CASCADE
);
COMMENT ON TABLE project_self_supplied_items IS 'Linh kien nhom tu mua (khong co trong kho), nhom truong nhap khi tao/sua project';


CREATE TABLE borrow_handover_photos (
    photo_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    borrow_request_id uuid NOT NULL,
    photo_type character varying(20) NOT NULL,
    photo_url character varying(500) NOT NULL,
    storage_key character varying(255) NOT NULL,
    ai_result character varying(20),
    ai_detail jsonb,
    override_reason character varying(500),
    taken_by uuid NOT NULL,
    taken_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT borrow_handover_photos_pkey PRIMARY KEY (photo_id),
    CONSTRAINT borrow_handover_photos_borrow_request_id_fkey FOREIGN KEY (borrow_request_id) REFERENCES borrow_requests (borrow_request_id) ON DELETE CASCADE,
    CONSTRAINT borrow_handover_photos_taken_by_fkey FOREIGN KEY (taken_by) REFERENCES users (user_id)
);


CREATE TABLE borrow_return_slips (
    return_slip_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    slip_code character varying(20) NOT NULL,
    borrow_request_id uuid NOT NULL,
    status character varying(20) NOT NULL DEFAULT ('Pending'::character varying),
    appointment_date timestamp with time zone,
    note character varying(500),
    created_by uuid NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    reviewed_by uuid,
    reviewed_at timestamp with time zone,
    review_comment character varying(500),
    received_by uuid,
    received_at timestamp with time zone,
    updated_at timestamp with time zone NOT NULL DEFAULT (now()),
    CONSTRAINT borrow_return_slips_pkey PRIMARY KEY (return_slip_id),
    CONSTRAINT borrow_return_slips_borrow_request_id_fkey FOREIGN KEY (borrow_request_id) REFERENCES borrow_requests (borrow_request_id) ON DELETE CASCADE,
    CONSTRAINT borrow_return_slips_created_by_fkey FOREIGN KEY (created_by) REFERENCES users (user_id),
    CONSTRAINT borrow_return_slips_received_by_fkey FOREIGN KEY (received_by) REFERENCES users (user_id),
    CONSTRAINT borrow_return_slips_reviewed_by_fkey FOREIGN KEY (reviewed_by) REFERENCES users (user_id)
);


CREATE TABLE inventory_transactions (
    transaction_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    type character varying(30) NOT NULL,
    component_id uuid NOT NULL,
    cabinet_id uuid,
    item_id uuid,
    quantity_change integer NOT NULL,
    reason character varying(255),
    receipt_id uuid,
    created_by uuid NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    audit_id uuid,
    borrow_request_id uuid,
    CONSTRAINT inventory_transactions_pkey PRIMARY KEY (transaction_id),
    CONSTRAINT inventory_transactions_audit_id_fkey FOREIGN KEY (audit_id) REFERENCES inventory_audits (audit_id),
    CONSTRAINT inventory_transactions_borrow_request_id_fkey FOREIGN KEY (borrow_request_id) REFERENCES borrow_requests (borrow_request_id),
    CONSTRAINT inventory_transactions_cabinet_id_fkey FOREIGN KEY (cabinet_id) REFERENCES storage_cabinets (cabinet_id),
    CONSTRAINT inventory_transactions_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id),
    CONSTRAINT inventory_transactions_created_by_fkey FOREIGN KEY (created_by) REFERENCES users (user_id),
    CONSTRAINT inventory_transactions_item_id_fkey FOREIGN KEY (item_id) REFERENCES component_items (item_id) ON DELETE SET NULL,
    CONSTRAINT inventory_transactions_receipt_id_fkey FOREIGN KEY (receipt_id) REFERENCES stock_receipts (receipt_id)
);


CREATE TABLE borrow_items (
    borrow_item_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    borrow_request_id uuid NOT NULL,
    component_id uuid NOT NULL,
    component_item_id uuid,
    status character varying(20) NOT NULL DEFAULT ('Pending'::character varying),
    issued_at timestamp with time zone,
    returned_at timestamp with time zone,
    return_condition character varying(255),
    quantity integer NOT NULL DEFAULT 1,
    returned_quantity integer,
    return_photo_id uuid,
    CONSTRAINT borrow_items_pkey PRIMARY KEY (borrow_item_id),
    CONSTRAINT borrow_items_borrow_request_id_fkey FOREIGN KEY (borrow_request_id) REFERENCES borrow_requests (borrow_request_id) ON DELETE CASCADE,
    CONSTRAINT borrow_items_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id),
    CONSTRAINT borrow_items_component_item_id_fkey FOREIGN KEY (component_item_id) REFERENCES component_items (item_id),
    CONSTRAINT borrow_items_return_photo_id_fkey FOREIGN KEY (return_photo_id) REFERENCES borrow_handover_photos (photo_id)
);


CREATE TABLE borrow_return_slip_items (
    return_slip_id uuid NOT NULL,
    borrow_item_id uuid NOT NULL,
    quantity integer NOT NULL,
    CONSTRAINT borrow_return_slip_items_pkey PRIMARY KEY (return_slip_id, borrow_item_id),
    CONSTRAINT borrow_return_slip_items_borrow_item_id_fkey FOREIGN KEY (borrow_item_id) REFERENCES borrow_items (borrow_item_id) ON DELETE CASCADE,
    CONSTRAINT borrow_return_slip_items_return_slip_id_fkey FOREIGN KEY (return_slip_id) REFERENCES borrow_return_slips (return_slip_id) ON DELETE CASCADE
);


CREATE TABLE issue_reports (
    issue_report_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    borrow_item_id uuid,
    component_item_id uuid NOT NULL,
    reported_by uuid NOT NULL,
    issue_type character varying(20) NOT NULL,
    description text NOT NULL,
    image_url character varying(500),
    status character varying(20) NOT NULL DEFAULT ('Open'::character varying),
    resolved_by uuid,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    resolved_at timestamp with time zone,
    CONSTRAINT issue_reports_pkey PRIMARY KEY (issue_report_id),
    CONSTRAINT issue_reports_borrow_item_id_fkey FOREIGN KEY (borrow_item_id) REFERENCES borrow_items (borrow_item_id),
    CONSTRAINT issue_reports_component_item_id_fkey FOREIGN KEY (component_item_id) REFERENCES component_items (item_id),
    CONSTRAINT issue_reports_reported_by_fkey FOREIGN KEY (reported_by) REFERENCES users (user_id),
    CONSTRAINT issue_reports_resolved_by_fkey FOREIGN KEY (resolved_by) REFERENCES users (user_id)
);


CREATE INDEX ix_audit_logs_created_at ON audit_logs (created_at);


CREATE INDEX ix_audit_logs_user_id ON audit_logs (user_id);


CREATE INDEX ix_borrow_handover_photos_request ON borrow_handover_photos (borrow_request_id);


CREATE INDEX "IX_borrow_handover_photos_taken_by" ON borrow_handover_photos (taken_by);


CREATE INDEX "IX_borrow_items_component_id" ON borrow_items (component_id);


CREATE INDEX ix_borrow_items_component_item ON borrow_items (component_item_id);


CREATE INDEX ix_borrow_items_request_id ON borrow_items (borrow_request_id);


CREATE INDEX "IX_borrow_items_return_photo_id" ON borrow_items (return_photo_id);


CREATE UNIQUE INDEX borrow_requests_request_code_key ON borrow_requests (request_code);


CREATE INDEX "IX_borrow_requests_class_id" ON borrow_requests (class_id);


CREATE INDEX "IX_borrow_requests_project_id" ON borrow_requests (project_id);


CREATE INDEX ix_borrow_requests_requester_id ON borrow_requests (requester_id);


CREATE INDEX "IX_borrow_requests_reviewed_by" ON borrow_requests (reviewed_by);


CREATE INDEX ix_borrow_requests_room_status ON borrow_requests (room_id, status);


CREATE INDEX ix_borrow_requests_status ON borrow_requests (status);


CREATE INDEX ix_borrow_return_slip_items_item ON borrow_return_slip_items (borrow_item_id);


CREATE UNIQUE INDEX borrow_return_slips_slip_code_key ON borrow_return_slips (slip_code);


CREATE INDEX "IX_borrow_return_slips_created_by" ON borrow_return_slips (created_by);


CREATE INDEX "IX_borrow_return_slips_received_by" ON borrow_return_slips (received_by);


CREATE INDEX ix_borrow_return_slips_request ON borrow_return_slips (borrow_request_id);


CREATE INDEX "IX_borrow_return_slips_reviewed_by" ON borrow_return_slips (reviewed_by);


CREATE INDEX ix_borrow_return_slips_status_date ON borrow_return_slips (status, appointment_date);


CREATE INDEX ix_class_students_student_id ON class_students (student_id);


CREATE UNIQUE INDEX classes_class_code_semester_id_key ON classes (class_code, semester_id);


CREATE INDEX ix_classes_course_id ON classes (course_id);


CREATE INDEX ix_classes_instructor_id ON classes (instructor_id);


CREATE INDEX ix_classes_semester_id ON classes (semester_id);


CREATE INDEX ix_component_images_component_id ON component_images (component_id);


CREATE UNIQUE INDEX component_items_item_code_key ON component_items (item_code);


CREATE INDEX ix_component_items_cabinet_id ON component_items (cabinet_id);


CREATE INDEX ix_component_items_component_id ON component_items (component_id);


CREATE INDEX "IX_component_items_receipt_item_id" ON component_items (receipt_item_id);


CREATE INDEX ix_component_items_status ON component_items (status);


CREATE UNIQUE INDEX ux_component_items_serial ON component_items (component_id, serial_number) WHERE ((serial_number IS NOT NULL) AND ((status)::text <> ALL ((ARRAY['Retired'::character varying, 'Lost'::character varying])::text[])));


CREATE INDEX ix_component_specs_component_id ON component_specs (component_id);


CREATE INDEX "IX_component_tutorials_author_id" ON component_tutorials (author_id);


CREATE INDEX "IX_component_tutorials_component_id" ON component_tutorials (component_id);


CREATE UNIQUE INDEX components_component_code_key ON components (component_code);


CREATE INDEX ix_components_category_id ON components (category_id);


CREATE INDEX "IX_consumable_stocks_cabinet_id" ON consumable_stocks (cabinet_id);


CREATE UNIQUE INDEX courses_course_code_key ON courses (course_code);


CREATE INDEX ix_courses_room_id ON courses (room_id);


CREATE UNIQUE INDEX instructor_profiles_instructor_code_key ON instructor_profiles (instructor_code);


CREATE UNIQUE INDEX instructor_profiles_user_id_key ON instructor_profiles (user_id);


CREATE INDEX "IX_inventory_audit_counts_component_id" ON inventory_audit_counts (component_id);


CREATE INDEX ix_inventory_audit_extras_audit ON inventory_audit_extras (audit_id);


CREATE INDEX "IX_inventory_audit_extras_component_id" ON inventory_audit_extras (component_id);


CREATE INDEX "IX_inventory_audit_missing_items_item_id" ON inventory_audit_missing_items (item_id);


CREATE INDEX "IX_inventory_audits_auditor_id" ON inventory_audits (auditor_id);


CREATE INDEX "IX_inventory_audits_cabinet_id" ON inventory_audits (cabinet_id);


CREATE INDEX "IX_inventory_audits_reviewed_by" ON inventory_audits (reviewed_by);


CREATE INDEX ix_inventory_transactions_audit_id ON inventory_transactions (audit_id) WHERE (audit_id IS NOT NULL);


CREATE INDEX ix_inventory_transactions_borrow_request ON inventory_transactions (borrow_request_id) WHERE (borrow_request_id IS NOT NULL);


CREATE INDEX "IX_inventory_transactions_cabinet_id" ON inventory_transactions (cabinet_id);


CREATE INDEX ix_inventory_transactions_component_id ON inventory_transactions (component_id);


CREATE INDEX ix_inventory_transactions_created_at ON inventory_transactions (created_at);


CREATE INDEX "IX_inventory_transactions_created_by" ON inventory_transactions (created_by);


CREATE INDEX ix_inventory_transactions_item_id ON inventory_transactions (item_id);


CREATE INDEX ix_inventory_transactions_receipt_id ON inventory_transactions (receipt_id);


CREATE INDEX "IX_issue_reports_borrow_item_id" ON issue_reports (borrow_item_id);


CREATE INDEX ix_issue_reports_component_item ON issue_reports (component_item_id);


CREATE INDEX "IX_issue_reports_reported_by" ON issue_reports (reported_by);


CREATE INDEX "IX_issue_reports_resolved_by" ON issue_reports (resolved_by);


CREATE INDEX ix_lab_room_components_component_id ON lab_room_components (component_id);


CREATE INDEX "IX_lab_room_staff_user_id" ON lab_room_staff (user_id);


CREATE UNIQUE INDEX lab_rooms_room_code_key ON lab_rooms (room_code);


CREATE INDEX ix_notifications_user_created ON notifications (user_id, created_at DESC);


CREATE INDEX ix_notifications_user_unread ON notifications (user_id) WHERE (is_read = false);


CREATE UNIQUE INDEX permissions_permission_code_key ON permissions (permission_code);


CREATE INDEX "IX_project_components_component_id" ON project_components (component_id);


CREATE INDEX ix_project_self_supplied_items_project_id ON project_self_supplied_items (project_id);


CREATE INDEX ix_projects_class_id ON projects (class_id);


CREATE INDEX "IX_projects_final_reviewed_by" ON projects (final_reviewed_by);


CREATE INDEX ix_projects_owner_id ON projects (owner_id);


CREATE INDEX "IX_projects_reviewed_by" ON projects (reviewed_by);


CREATE UNIQUE INDEX projects_team_id_key ON projects (team_id) WHERE (team_id IS NOT NULL);


CREATE INDEX ix_role_permissions_perm_id ON role_permissions (permission_id);


CREATE UNIQUE INDEX roles_role_name_key ON roles (role_name);


CREATE UNIQUE INDEX semesters_semester_code_key ON semesters (semester_code);


CREATE INDEX "IX_stock_receipt_items_cabinet_id" ON stock_receipt_items (cabinet_id);


CREATE INDEX ix_stock_receipt_items_component_id ON stock_receipt_items (component_id);


CREATE UNIQUE INDEX ux_stock_receipt_items_line ON stock_receipt_items (receipt_id, component_id, cabinet_id);


CREATE INDEX "IX_stock_receipts_cancelled_by" ON stock_receipts (cancelled_by);


CREATE INDEX "IX_stock_receipts_created_by" ON stock_receipts (created_by);


CREATE INDEX ix_stock_receipts_received_at ON stock_receipts (received_at);


CREATE INDEX "IX_stock_receipts_updated_by" ON stock_receipts (updated_by);


CREATE UNIQUE INDEX stock_receipts_receipt_code_key ON stock_receipts (receipt_code);


CREATE INDEX ix_storage_cabinets_room_id ON storage_cabinets (room_id);


CREATE UNIQUE INDEX storage_cabinets_cabinet_code_key ON storage_cabinets (cabinet_code);


CREATE UNIQUE INDEX student_profiles_student_code_key ON student_profiles (student_code);


CREATE UNIQUE INDEX student_profiles_user_id_key ON student_profiles (user_id);


CREATE INDEX ix_team_members_student_id ON team_members (student_id);


CREATE INDEX "IX_teams_leader_id" ON teams (leader_id);


CREATE INDEX "IX_teams_pending_leader_id" ON teams (pending_leader_id);


CREATE UNIQUE INDEX teams_class_id_team_name_key ON teams (class_id, team_name);


CREATE INDEX ix_user_roles_role_id ON user_roles (role_id);


CREATE UNIQUE INDEX users_email_key ON users (email);


CREATE UNIQUE INDEX users_username_key ON users (username);


CREATE INDEX ix_verification_codes_user_purpose ON verification_codes (user_id, purpose, created_at DESC);


CREATE TABLE stock_disposals (
    disposal_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    disposal_code character varying(30) NOT NULL,
    room_id uuid NOT NULL,
    reason text NOT NULL,
    note text,
    status character varying(20) NOT NULL DEFAULT ('Pending'::character varying),
    created_by uuid NOT NULL,
    created_at timestamp with time zone NOT NULL DEFAULT (now()),
    reviewed_by uuid,
    reviewed_at timestamp with time zone,
    review_note text,
    updated_at timestamp with time zone,
    CONSTRAINT stock_disposals_pkey PRIMARY KEY (disposal_id),
    CONSTRAINT stock_disposals_disposal_code_key UNIQUE (disposal_code),
    CONSTRAINT stock_disposals_room_id_fkey FOREIGN KEY (room_id) REFERENCES lab_rooms (room_id),
    CONSTRAINT stock_disposals_created_by_fkey FOREIGN KEY (created_by) REFERENCES users (user_id),
    CONSTRAINT stock_disposals_reviewed_by_fkey FOREIGN KEY (reviewed_by) REFERENCES users (user_id)
);


CREATE TABLE stock_disposal_items (
    disposal_item_id uuid NOT NULL DEFAULT (gen_random_uuid()),
    disposal_id uuid NOT NULL,
    component_id uuid NOT NULL,
    cabinet_id uuid NOT NULL,
    item_id uuid,
    quantity integer NOT NULL DEFAULT 1,
    note text,
    CONSTRAINT stock_disposal_items_pkey PRIMARY KEY (disposal_item_id),
    CONSTRAINT stock_disposal_items_disposal_id_fkey FOREIGN KEY (disposal_id) REFERENCES stock_disposals (disposal_id) ON DELETE CASCADE,
    CONSTRAINT stock_disposal_items_component_id_fkey FOREIGN KEY (component_id) REFERENCES components (component_id),
    CONSTRAINT stock_disposal_items_cabinet_id_fkey FOREIGN KEY (cabinet_id) REFERENCES storage_cabinets (cabinet_id),
    CONSTRAINT stock_disposal_items_item_id_fkey FOREIGN KEY (item_id) REFERENCES component_items (item_id)
);


CREATE INDEX ix_inventory_audits_room_id ON inventory_audits (room_id);


CREATE INDEX ix_inventory_audit_extras_receipt_id ON inventory_audit_extras (receipt_id) WHERE receipt_id IS NOT NULL;


CREATE INDEX ix_stock_disposals_room_id ON stock_disposals (room_id);


CREATE INDEX ix_stock_disposals_status ON stock_disposals (status);


CREATE INDEX ix_stock_disposal_items_disposal_id ON stock_disposal_items (disposal_id);


