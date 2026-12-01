-- V2: Seed 15 sample products with initial inventory and 1 sample reservation
INSERT INTO products (sku, name, price, description) VALUES
('SKU-LAP-001', 'Laptop Dell Latitude 5440', 21500000.00, 'Core i5-1335U, 16GB RAM, 512GB SSD'),
('SKU-LAP-002', 'Laptop ThinkPad T14 Gen 4', 24900000.00, 'Core i7-1355U, 16GB RAM, 512GB SSD'),
('SKU-LAP-003', 'MacBook Air M3 13 inch', 27990000.00, 'Apple M3, 16GB Unified Memory, 256GB SSD'),
('SKU-MON-004', 'Man hinh Dell UltraSharp U2424H', 6450000.00, '23.8 inch FHD IPS 120Hz USB-C'),
('SKU-MON-005', 'Man hinh LG 27UP600 4K', 6890000.00, '27 inch UHD 4K IPS VESA DisplayHDR 400'),
('SKU-KEY-006', 'Ban phim co Keychron K8 Pro', 2350000.00, 'Wireless TKL QMK/VIA Red Switch'),
('SKU-KEY-007', 'Ban phim Logitech MX Keys S', 2690000.00, 'Low-profile Wireless Bluetooth/Bolt'),
('SKU-MOU-008', 'Chuot Logitech MX Master 3S', 2290000.00, '8000 DPI Quiet Click USB-C'),
('SKU-MOU-009', 'Chuot Razer DeathAdder V3', 1590000.00, 'Ergonomic Wired Gaming Mouse'),
('SKU-SSD-010', 'O cung SSD Samsung 990 PRO 1TB', 2850000.00, 'NVMe M.2 PCIe Gen4 x4'),
('SKU-SSD-011', 'O cung di dong SanDisk Extreme 1TB', 2790000.00, 'USB 3.2 Gen 2 1050MB/s'),
('SKU-RAM-012', 'RAM Kingston Fury Beast 16GB DDR5', 1450000.00, 'DDR5 5600MHz CL40'),
('SKU-NET-013', 'Router Wi-Fi 6 TP-Link Archer AX55', 1650000.00, 'AX3000 Dual Band Gigabit'),
('SKU-HUB-014', 'Hub USB-C Anker 7-in-1 555', 1190000.00, 'HDMI 4K@60Hz, PD 100W, Ethernet'),
('SKU-CAM-015', 'Webcam Logitech C922 Pro Stream', 1950000.00, 'Full HD 1080p 30fps / 720p 60fps')
ON CONFLICT (sku) DO NOTHING;

INSERT INTO inventory (product_id, available_qty, reserved_qty, version)
SELECT p.id,
       CASE p.sku
           WHEN 'SKU-LAP-001' THEN 15
           WHEN 'SKU-LAP-002' THEN 10
           WHEN 'SKU-LAP-003' THEN 8
           WHEN 'SKU-MON-004' THEN 25
           WHEN 'SKU-MON-005' THEN 20
           WHEN 'SKU-KEY-006' THEN 40
           WHEN 'SKU-KEY-007' THEN 35
           WHEN 'SKU-MOU-008' THEN 50
           WHEN 'SKU-MOU-009' THEN 45
           WHEN 'SKU-SSD-010' THEN 60
           WHEN 'SKU-SSD-011' THEN 30
           WHEN 'SKU-RAM-012' THEN 80
           WHEN 'SKU-NET-013' THEN 22
           WHEN 'SKU-HUB-014' THEN 55
           WHEN 'SKU-CAM-015' THEN 18
           ELSE 10
       END,
       CASE WHEN p.sku = 'SKU-CAM-015' THEN 2 ELSE 0 END,
       1
FROM products p
ON CONFLICT (product_id) DO NOTHING;

INSERT INTO stock_reservations (order_id, product_id, qty, status)
SELECT 'ORD-SEED-001', p.id, 2, 'RESERVED'
FROM products p
WHERE p.sku = 'SKU-CAM-015'
ON CONFLICT (order_id, product_id) DO NOTHING;

