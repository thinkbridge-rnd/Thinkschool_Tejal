-- Sample Tag/Category data for the SQL set-operations exercise (Query.sql).
-- Run against quotes.db after migration 20261214092020_AddQuoteTagAndCategory.
-- Only Tag and Category change; text, authors, IDs, CreatedBy and CreatedAt stay as they are.
-- Safe to run more than once: every statement sets fixed values by Id.
--
-- Resulting layout (active quotes):
--   classic only : Marie Curie, Nelson Mandela, Maya Angelou
--   modern only  : Steve Jobs, Grace Hopper
--   both         : Albert Einstein, Robert Collier
--   no tags      : Ada Lovelace, Tejal, CreatedAt Test (Tag and Category stay NULL)
--   tags in both categories (UNION removes them once): courage, curiosity, success

BEGIN TRANSACTION;

-- Albert Einstein: classic + modern
UPDATE Quotes SET Tag = 'imagination',  Category = 'classic' WHERE Id = '48867FA7-A724-4E86-B14E-FE2E8DB7F6B3';
UPDATE Quotes SET Tag = 'balance',      Category = 'modern'  WHERE Id = '9DADA916-F57D-469D-933A-578565408684';

-- Robert Collier: classic + modern
UPDATE Quotes SET Tag = 'success',      Category = 'classic' WHERE Id = '50F1F035-EF91-47B6-BC68-23B430D8BE98';
UPDATE Quotes SET Tag = 'perseverance', Category = 'classic' WHERE Id = '5CFF6319-CEFD-4F3D-9460-18C4F041D3D9';
UPDATE Quotes SET Tag = 'success',      Category = 'modern'  WHERE Id = 'D5BA84DA-2B1F-455E-9DDD-2020B851C888';
UPDATE Quotes SET Tag = 'success',      Category = 'modern'  WHERE Id = '71FE71E6-7E67-46A7-AF02-B398CCC1F2A5';

-- Classic only
UPDATE Quotes SET Tag = 'courage',      Category = 'classic' WHERE Id = '5C207B28-56C7-4AC2-AF80-2B0987B6A84B'; -- Marie Curie
UPDATE Quotes SET Tag = 'curiosity',    Category = 'classic' WHERE Id = 'BE77E5BE-ADB8-418A-846F-A5A67FEC7C72'; -- Marie Curie
UPDATE Quotes SET Tag = 'perseverance', Category = 'classic' WHERE Id = 'F983AEEC-54AA-49F7-855B-9DC07860B954'; -- Nelson Mandela
UPDATE Quotes SET Tag = 'education',    Category = 'classic' WHERE Id = 'D7B4AC64-5ABE-41A2-AE19-A56D24D7BB22'; -- Nelson Mandela
UPDATE Quotes SET Tag = 'change',       Category = 'classic' WHERE Id = '6F2B213B-8BA3-4C88-ABA9-F3983254C951'; -- Maya Angelou
UPDATE Quotes SET Tag = 'perseverance', Category = 'classic' WHERE Id = '909CC225-2008-4F77-9339-465A8268BCC1'; -- Maya Angelou

-- Modern only
UPDATE Quotes SET Tag = 'innovation',   Category = 'modern'  WHERE Id = '06DAC256-4FFD-4D8D-8244-33CA7089ADC1'; -- Steve Jobs
UPDATE Quotes SET Tag = 'curiosity',    Category = 'modern'  WHERE Id = '2EDBC64B-054A-4D39-BF5A-15320035C20E'; -- Steve Jobs
UPDATE Quotes SET Tag = 'courage',      Category = 'modern'  WHERE Id = 'FCB4C75F-96D9-45AB-B9DD-FF83FB023B6C'; -- Grace Hopper
UPDATE Quotes SET Tag = 'innovation',   Category = 'modern'  WHERE Id = '2328649F-732E-4F8B-B961-6B58FBC841E6'; -- Grace Hopper

COMMIT;
