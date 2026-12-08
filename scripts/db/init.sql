-- Schema para a Plataforma de Venda com Estoque Escasso (Fatias 1, 2, 3 e 4 — Marcos 1, 2 e 3)
-- PostgreSQL 16

CREATE TABLE IF NOT EXISTS products (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    name VARCHAR(150) NOT NULL,
    description TEXT,
    origin VARCHAR(150) NOT NULL,
    notes TEXT NOT NULL,
    price NUMERIC(10, 2) NOT NULL CHECK (price >= 0),
    image_url TEXT,
    stock_quantity INT NOT NULL CHECK (stock_quantity >= 0),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS orders (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    product_id UUID NOT NULL REFERENCES products(id),
    quantity INT NOT NULL DEFAULT 1 CHECK (quantity = 1), -- RN03: Cada pedido corresponde a 1 unidade
    total_amount NUMERIC(10, 2) NOT NULL CHECK (total_amount >= 0),
    customer_name VARCHAR(150) NOT NULL,
    customer_email VARCHAR(150) NOT NULL,
    payment_method VARCHAR(30) NOT NULL DEFAULT 'Card',  -- RF03: Card, Pix ou Boleto
    payment_token VARCHAR(120) NOT NULL DEFAULT 'tok_card_visa', -- RNF16: Somente token opaco do gateway
    gateway_charge_id VARCHAR(100),
    status VARCHAR(50) NOT NULL,
    failure_reason TEXT,
    version INT NOT NULL DEFAULT 1 CHECK (version >= 1),  -- RN05: Versão do agregado para descarte de eventos obsoletos
    reserved_at TIMESTAMPTZ,
    reservation_expires_at TIMESTAMPTZ,                   -- RN02: Validade de 15 minutos da reserva
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_orders_expired_reservations
    ON orders (reservation_expires_at ASC)
    WHERE status = 'StockReserved';

-- OE2 / RNF07: Tabela de saída transacional (Transactional Outbox)
CREATE TABLE IF NOT EXISTS outbox_messages (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    aggregate_id UUID NOT NULL,
    aggregate_version INT NOT NULL DEFAULT 1,
    event_type VARCHAR(120) NOT NULL,
    routing_key VARCHAR(120) NOT NULL,
    payload JSONB NOT NULL,
    correlation_id VARCHAR(120),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    processed_at TIMESTAMPTZ,
    error TEXT
);

CREATE INDEX IF NOT EXISTS idx_outbox_unprocessed
    ON outbox_messages (created_at ASC)
    WHERE processed_at IS NULL;

-- RN07 / RNF06: Registro de chaves de idempotência na interface de checkout
CREATE TABLE IF NOT EXISTS idempotency_keys (
    key VARCHAR(120) PRIMARY KEY,
    request_hash VARCHAR(128) NOT NULL,
    order_id UUID NOT NULL REFERENCES orders(id) ON DELETE CASCADE,
    status_code INT NOT NULL,
    response_payload JSONB NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- RNF06 / RN05: Registro de mensagens processadas pelos consumidores e webhooks para idempotência
CREATE TABLE IF NOT EXISTS processed_messages (
    message_id UUID NOT NULL,
    consumer_name VARCHAR(100) NOT NULL,
    aggregate_id UUID NOT NULL,
    aggregate_version INT NOT NULL,
    processed_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    PRIMARY KEY (message_id, consumer_name)
);

-- RNF11: Fila de mensagens mortas (Dead-Letter Queue — DLQ) com causa classificada
CREATE TABLE IF NOT EXISTS dead_letter_messages (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    message_id UUID NOT NULL,
    event_type VARCHAR(120) NOT NULL,
    routing_key VARCHAR(120) NOT NULL,
    aggregate_id UUID NOT NULL,
    payload JSONB NOT NULL,
    failure_reason TEXT NOT NULL,
    exception_type VARCHAR(150) NOT NULL,
    retry_count INT NOT NULL DEFAULT 0,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- OE5 / RF05 / RN08: Relatórios e Itens de Conciliação Diária por Arquivo (ETL)
CREATE TABLE IF NOT EXISTS reconciliation_reports (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    settlement_date TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    file_name VARCHAR(200) NOT NULL,
    file_hash VARCHAR(128) NOT NULL UNIQUE, -- RF05 / RNF06: Idempotência de reprocessamento do mesmo arquivo
    total_file_records INT NOT NULL DEFAULT 0,
    total_store_orders INT NOT NULL DEFAULT 0,
    matched_count INT NOT NULL DEFAULT 0,
    missing_in_store_count INT NOT NULL DEFAULT 0,
    missing_in_file_count INT NOT NULL DEFAULT 0,
    amount_mismatch_count INT NOT NULL DEFAULT 0,
    status_mismatch_count INT NOT NULL DEFAULT 0,
    pending_discrepancies_count INT NOT NULL DEFAULT 0,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS reconciliation_items (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    report_id UUID NOT NULL REFERENCES reconciliation_reports(id) ON DELETE CASCADE,
    order_id UUID,
    transaction_id VARCHAR(100),
    category VARCHAR(50) NOT NULL,          -- Matched, MissingInStore, MissingInFile, AmountMismatch, StatusMismatch
    store_status VARCHAR(50),
    gateway_status VARCHAR(50),
    store_amount NUMERIC(10, 2),
    gateway_amount NUMERIC(10, 2),
    is_discrepancy BOOLEAN NOT NULL DEFAULT FALSE,
    treatment_status VARCHAR(50) NOT NULL DEFAULT 'Resolved', -- PendingReview para divergências (RN08)
    description TEXT NOT NULL,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- Seed inicial com os 3 produtos de café especial (RF01)
INSERT INTO products (id, name, description, origin, notes, price, image_url, stock_quantity)
VALUES 
    (
        '11111111-1111-1111-1111-111111111111',
        'Serra do Caparaó',
        'Lote exclusivo colhido nas encostas do Caparaó. Perfil sensorial equilibrado com notas florais e corpo aveludado.',
        'Espírito Santo · 250g',
        'Caramelo, cacau e frutas amarelas',
        48.00,
        'https://images.unsplash.com/photo-1696568720409-fd8d89eafa1d?auto=format&fit=crop&w=1000&q=85',
        10
    ),
    (
        '22222222-2222-2222-2222-222222222222',
        'Mantiqueira',
        'Produzido em alta altitude no sul de Minas. Doçura acentuada e retrogosto prolongado de cacau nobre.',
        'Minas Gerais · 250g',
        'Mel, castanha e chocolate ao leite',
        52.00,
        'https://images.unsplash.com/photo-1696568720340-511ebe9c838d?auto=format&fit=crop&w=1000&q=85',
        5
    ),
    (
        '33333333-3333-3333-3333-333333333333',
        'Chapada Diamantina',
        'Micro-lote de terroir vulcânico e altitude elevada. Acidez cítrica brilhante e aroma marcante.',
        'Bahia · 250g',
        'Rapadura, laranja e especiarias',
        56.00,
        'https://images.unsplash.com/photo-1585849603483-3801c6ff7a1d?auto=format&fit=crop&w=1000&q=85',
        2
    )
ON CONFLICT (id) DO NOTHING;
