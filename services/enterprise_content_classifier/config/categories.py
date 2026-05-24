CATEGORIES = [
    {
        "id": 1,
        "label": "Compliment / Admiration",
        "description": "Praise, admiration, or appreciation for the photo or creator.",
        "examples": [
            "The simplicity of this shot makes it incredibly powerful",
            "The emotion you manage to convey through a photo is remarkable",
            "This is stunning, love the composition",
            "Your photography always leaves me speechless",
            "Absolutely beautiful shot"
        ],
        "keywords": {
            "positive_words": [
                "stunning", "beautiful", "gorgeous", "amazing", "incredible",
                "powerful", "remarkable", "breathtaking", "love", "lovely",
                "perfect", "excellent", "wonderful", "fantastic", "great",
                "awesome", "brilliant", "inspiring", "emotional", "moving",
                "speechless", "masterpiece", "talent", "talented", "gifted",
                "composition", "lighting", "simplicity", "capture", "captured"
            ],
            "patterns": [
                "love this", "love your", "so beautiful", "so powerful",
                "well done", "keep it up", "great shot", "great photo",
                "love the", "this is amazing", "this is stunning",
                "you are so talented", "your work is", "always inspiring"
            ]
        }
    },
    {
        "id": 2,
        "label": "Question / Curiosity",
        "description": "Asking about camera, settings, location, or technique.",
        "examples": [
            "What camera did you use?",
            "Where was this taken?",
            "What lens is this?",
            "How did you edit this?",
            "What settings did you shoot at?"
        ],
        "keywords": {
            "patterns": [
                "what camera", "which camera", "what lens", "which lens",
                "where is this", "where was this", "where are you",
                "how did you", "how do you", "what settings",
                "what preset", "what filter", "how to edit",
                "can you share", "do you sell prints"
            ]
        }
    },
    {
        "id": 3,
        "label": "Emotional Response",
        "description": "Comment expresses a strong personal feeling triggered by the photo.",
        "examples": [
            "This made me cry",
            "I feel so calm looking at this",
            "This brings back so many memories",
            "Makes me want to travel",
            "This photo healed my soul"
        ],
        "keywords": {
            "emotion_words": [
                "feel", "feeling", "felt", "emotion", "memories", "memory",
                "nostalgic", "nostalgic", "cry", "tears", "healed", "calm",
                "peaceful", "happy", "sad", "longing", "reminds", "reminded"
            ],
            "patterns": [
                "made me", "makes me", "this made", "brings back",
                "reminds me", "i feel", "so calming", "so peaceful",
                "want to travel", "miss this place"
            ]
        }
    },
    {
        "id": 4,
        "label": "Spam / Promotional",
        "description": "Self-promotion, follow-for-follow, unrelated links, or bot comments.",
        "examples": [
            "Follow me back!",
            "Check out my page",
            "Nice pic! Follow for follow?",
            "DM me for promo",
            "Click the link in my bio"
        ],
        "keywords": {
            "spam_words": [
                "follow", "follow back", "f4f", "follow4follow",
                "check my", "visit my", "link in bio", "dm me",
                "promo", "promotion", "collab", "shoutout",
                "buy", "cheap", "discount", "offer", "sale"
            ],
            "patterns": [
                "follow me", "follow back", "check out my",
                "link in my bio", "dm for", "follow for follow",
                "nice pic follow", "collab with me"
            ]
        }
    },
    {
        "id": 5,
        "label": "Tagging / Mention",
        "description": "Comment is tagging someone or directing them to the post.",
        "examples": [
            "@john look at this!",
            "This is so you @sarah",
            "Sending this to @mike",
            "@everyone needs to see this"
        ],
        "keywords": {
            "patterns": [
                "@"
            ]
        }
    },
    {
        "id": 6,
        "label": "Neutral / Observational",
        "description": "Factual or descriptive observation about the photo with no strong emotion.",
        "examples": [
            "Shot in black and white",
            "Long exposure I assume",
            "This looks like Iceland",
            "Golden hour lighting"
        ],
        "keywords": {
            "neutral_words": [
                "looks like", "seems like", "probably", "assume",
                "black and white", "long exposure", "golden hour",
                "portrait", "landscape", "aerial", "drone", "film"
            ],
            "patterns": [
                "taken in", "shot in", "looks like", "this must be",
                "i think this is", "golden hour", "long exposure"
            ]
        }
    }
]

LABELS = [cat["label"] for cat in CATEGORIES]
CATEGORY_MAP = {cat["label"]: cat for cat in CATEGORIES}

def get_category_description(label: str) -> str:
    return CATEGORY_MAP.get(label, {}).get("description", "")

def get_category_examples(label: str) -> list:
    return CATEGORY_MAP.get(label, {}).get("examples", [])