-- V020 (owner: comment-service): TD-MOD-01. A decision on a comment without a moderation.queue row had nowhere to keep
-- the reviewer's note, so it was silently dropped. Forward-only, additive; 500 matches the API limit.
ALTER TABLE comments.enriched_comments
    ADD COLUMN moderation_note text NULL CHECK (char_length(moderation_note) <= 500);
