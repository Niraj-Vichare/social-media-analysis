"""Generate ``demo_comments.csv``: a synthetic, labelled comment dataset for the demo (TARGET_SPEC §11).

Everything is fictional: usernames carry a ``demo_`` prefix or are obvious bot handles, ids are made up,
texts are templates. The output is deterministic (fixed seed), so re-running reproduces the same file::

    python services/Enterprise.FakeMetaProducer/Data/generate_demo_comments.py

Columns: ``CommentId,PostId,CreatorId,UserId,Username,Text,ParentId,Timestamp,ExpectedLabel``. String
fields are quoted, ``CreatorId`` is an unquoted integer, ``Timestamp`` is ISO-8601 UTC (``Z``).
Mix: ~30 % spam (link-in-bio, giveaways, crypto, ALL CAPS, duplicated texts, a velocity burst from one
account) and ham (questions, praise, emotional reactions, Hinglish/Hindi/Spanish, replies via ``ParentId``).
"""
from __future__ import annotations

import csv
import random
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Optional

SEED = 20261212
OUT = Path(__file__).with_name("demo_comments.csv")
START = datetime(2026, 11, 15, 6, 0, 0, tzinfo=timezone.utc)
DAYS = 25

CREATORS = {
    1001: ("travel", ["Sunrise over the fjord", "Old town at night", "Desert road trip", "Island hopping"]),
    1002: ("food", ["Homemade ramen", "Street tacos tour", "Sourdough attempt #3", "Mango cheesecake"]),
    1003: ("fitness", ["Morning mobility flow", "Leg day basics", "5k training week 2", "Healthy meal prep"]),
}
HAM_USERS = [f"demo_{n}{s}" for n, s in [
    ("aria", "_travels"), ("kabir", ".photos"), ("sofia", "_eats"), ("mateo", "_runs"), ("priya", "_wanders"),
    ("liam", "_lifts"), ("yuki", ".sketches"), ("omar", "_cooks"), ("nina", "_daily"), ("ravi", "_explores"),
    ("elena", "_bakes"), ("tomas", "_trails"), ("meera", "_moves"), ("jonas", ".frames"), ("leila", "_tastes"),
    ("arjun", "_climbs"), ("clara", "_notes"), ("diego", "_rides"), ("ananya", "_reads"), ("felix", "_hikes"),
    ("ishaan", "_vlogs"), ("maya", "_garden"), ("noah", ".lens"), ("sara", "_yoga"), ("vikram", "_roams"),
    ("zoe", "_kitchen"), ("aditi", "_dance"), ("lucas", "_coffee"), ("hana", "_studio"), ("rohan", "_cycles"),
]]
SPAM_USERS = [
    "demo_free_followers_8812", "demo_crypto_king_9921", "demo_win_iphone_4471", "user8374920156",
    "demo_promo_bot_77", "demo_giftcard_drop_x", "demo_followback_4u_123", "user1029384756",
    "demo_cashapp_flip_55", "demo_dm_for_collab_909",
]
BURST_USER = "demo_cheap_likes_0001"

HAM_GENERIC = [
    "This is stunning, love the composition!", "Absolutely beautiful shot", "Your posts always make my day",
    "Wow, the colours here are unreal", "Saving this for later!", "This made me smile so much",
    "Incredible work as always", "I feel so calm looking at this", "This brings back so many memories",
    "Can you share more about this?", "Love this, keep it up!", "Best post this week honestly",
]
HAM_THEME = {
    "travel": ["Where was this taken?", "What camera did you use?", "Adding this to my bucket list",
               "How many days did you spend there?", "Was it crowded or this peaceful?", "Makes me want to travel right now"],
    "food": ["Can you share the recipe?", "How long did the broth take?", "This looks delicious!",
             "What flour do you use?", "Trying this on Sunday!", "My mouth is watering"],
    "fitness": ["How many sets do you do?", "Is this ok for beginners?", "Great form, very motivating",
                "What do you eat before training?", "Day 3 of following this plan!", "My knees thank you for this"],
}
HAM_MULTILINGUAL = [
    "Bhai ye jagah kahan hai? Bahut sundar 😍", "Kya baat hai, ekdum mast photo!", "Recipe share karo please 🙏",
    "बहुत सुंदर तस्वीर है", "आपका काम हमेशा प्रेरणा देता है", "¡Qué bonito! ¿Dónde es esto?",
    "Me encanta esta receta, gracias", "Increíble, sigue así 💪", "Kitna time laga isko banane mein?",
    "Muy buena rutina, la voy a probar",
]
REPLIES = ["@{u} I think it's in the caption!", "@{u} same question here", "@{u} totally agree 🙌",
           "@{u} it's in the highlights", "@{u} haha yes!", "@{u} ¡exacto!", "@{u} bilkul sahi"]
SPAM_TEXTS = [
    "Check the link in my bio for FREE followers!!!", "WIN a FREE iPhone 15!!! DM me now 📱🎁",
    "Earn $500/day trading BTC, DM me to learn how 💰", "FOLLOW ME FOR FOLLOW BACK!!!",
    "Get 10k likes in 1 hour 👉 link in bio", "🔥🔥 GIVEAWAY 🔥🔥 click my profile to claim your prize",
    "Crypto signals that 10x your money, join my channel", "Cheap followers, real accounts, DM for prices",
    "I MADE $3000 THIS WEEK WORKING FROM HOME ASK ME HOW", "Promote your page with us! Link in bio 💯",
    "Free gift card for the first 100 people, tap my bio", "Collab? DM us on the promo page for a shoutout",
]
DUPLICATED_SPAM = "Nice pic! Check out my page for amazing deals 💸"


@dataclass
class Row:
    """One comment before ids are assigned (ids follow timestamp order)."""

    post_id: str
    creator_id: int
    user: str
    text: str
    at: datetime
    label: str
    parent: Optional["Row"] = None
    comment_id: str = ""


def _user_id(username: str) -> str:
    return "5550" + f"{abs(hash_username(username)) % 10_000_000:07d}"


def hash_username(username: str) -> int:
    """Stable (process-independent) small hash for deterministic user ids."""
    value = 0
    for ch in username:
        value = (value * 131 + ord(ch)) % 1_000_000_007
    return value


def build(rng: random.Random) -> list[Row]:
    """Create all rows with timestamps; replies reference earlier ham rows on the same post."""
    rows: list[Row] = []
    posts = [(creator, f"17900{creator}{n:08d}", theme)
             for creator, (theme, titles) in CREATORS.items() for n, _ in enumerate(titles, start=1)]

    def when() -> datetime:
        return START + timedelta(seconds=rng.randrange(DAYS * 86_400))

    for creator, post_id, theme in posts:
        for _ in range(15):
            pool = rng.choices([HAM_GENERIC, HAM_THEME[theme], HAM_MULTILINGUAL], weights=[4, 5, 2])[0]
            rows.append(Row(post_id, creator, rng.choice(HAM_USERS), rng.choice(pool), when(), "ham"))
        ham_on_post = [r for r in rows if r.post_id == post_id]
        for parent in rng.sample(ham_on_post, 4):
            user = rng.choice([u for u in HAM_USERS if u != parent.user])
            reply_at = parent.at + timedelta(minutes=rng.randrange(2, 600))
            rows.append(Row(post_id, creator, user, rng.choice(REPLIES).format(u=parent.user), reply_at, "ham", parent))
        for _ in range(6):
            rows.append(Row(post_id, creator, rng.choice(SPAM_USERS), rng.choice(SPAM_TEXTS), when(), "spam"))
        for _ in range(2):
            rows.append(Row(post_id, creator, rng.choice(SPAM_USERS), DUPLICATED_SPAM, when(), "spam"))

    # Velocity burst: one account spams every post of creator 1002 within ~90 seconds, twice.
    burst_start = START + timedelta(days=10, hours=14)
    for round_ in range(2):
        for n, (creator, post_id, _) in enumerate(p for p in posts if p[0] == 1002):
            at = burst_start + timedelta(days=round_ * 5, seconds=n * 20 + rng.randrange(5))
            rows.append(Row(post_id, creator, BURST_USER, "CHEAP LIKES HERE 👉 LINK IN BIO!!!", at, "spam"))

    rows.sort(key=lambda r: r.at)
    for i, row in enumerate(rows, start=1):
        row.comment_id = "17841" + f"{i:012d}"
    return rows


def write(rows: list[Row], path: Path) -> None:
    """Write the CSV (strings quoted, CreatorId unquoted)."""
    with path.open("w", encoding="utf-8", newline="") as handle:
        writer = csv.writer(handle, quoting=csv.QUOTE_NONNUMERIC, lineterminator="\n")
        writer.writerow(["CommentId", "PostId", "CreatorId", "UserId", "Username", "Text", "ParentId", "Timestamp", "ExpectedLabel"])
        for r in rows:
            writer.writerow([r.comment_id, r.post_id, r.creator_id, _user_id(r.user), r.user, r.text,
                             r.parent.comment_id if r.parent else "", r.at.strftime("%Y-%m-%dT%H:%M:%SZ"), r.label])


if __name__ == "__main__":
    data = build(random.Random(SEED))
    write(data, OUT)
    spam = sum(r.label == "spam" for r in data)
    print(f"wrote {len(data)} rows ({spam} spam, {spam / len(data):.0%}) to {OUT.name}")
