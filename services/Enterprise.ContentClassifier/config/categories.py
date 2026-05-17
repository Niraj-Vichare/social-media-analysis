"""
Instagram comment categories.

Each category has:
- label: The category name
- description: What it means
- examples: Real examples (helps ML understand)
- keywords: Quick pattern matching words
"""
CATEGORIES = [
    {
        "id": 1,
        "label": "Query / Question",
        "description": "Asking for information or clarification.",
        "examples": [
            "Can you explain this feature?",
            "How do I use this?",
            "What does this mean?",
            "Where can I find the settings?",
            "Why is this happening?",
            "Could you help with this?"
        ],
        "keywords": {
            "question_words": [
                "who", "what", "where", "when", "why", "how",
                "can", "could", "would", "should", "is", "are",
                "does", "do", "did", "anyone", "someone"
            ],
            "patterns": [
                "?", "help me", "how to", "can you",
                "any idea", "do you know", "what happened",
                "why is", "how come", "pls help",
                "need help", "explain this", "wtf happened"
            ]
        }
    },

    {
        "id": 2,
        "label": "Abusive / Offensive",
        "description": "Insults, hate speech, harassment, toxic language.",
        "examples": [
            "You are completely useless.",
            "This is garbage",
            "You suck",
            "I hate this",
            "Worst app ever",
            "Stupid developers"
        ],
        "keywords": {
            "abuse_words": [
                "idiot", "stupid", "useless", "sucks", "hate",
                "dumb", "fool", "terrible", "awful", "garbage",
                "trash", "pathetic", "loser", "clown", "moron",
                "cringe", "annoying", "toxic", "scam", "fraud",
                "worst", "nonsense", "ridiculous"
            ],
            "patterns": [
                "shut up", "f*ck", "go away",
                "piece of shit", "waste of time",
                "worst app ever", "you suck",
                "this app sucks", "hate this app",
                "devs are useless"
            ]
        }
    },

    {
        "id": 3,
        "label": "Affirmative / Positive",
        "description": "Agreement, praise, appreciation, encouragement.",
        "examples": [
            "Excellent work, I loved this!",
            "Great update!",
            "Thank you so much",
            "Amazing feature",
            "Love it",
            "Best app ever"
        ],
        "keywords": {
            "positive_words": [
                "good", "great", "excellent", "amazing", "love",
                "awesome", "perfect", "thank", "appreciate",
                "best", "wonderful", "fantastic", "nice",
                "cool", "brilliant", "helpful", "clean",
                "smooth", "beautiful", "favorite", "legend"
            ],
            "patterns": [
                "well done", "good job", "keep it up",
                "love this", "works perfectly",
                "thank you", "finally fixed",
                "this is awesome", "huge improvement",
                "big fan", "really helpful"
            ]
        }
    },

    {
        "id": 4,
        "label": "Negative / Critical",
        "description": "Complaints, disagreement, criticism without abuse.",
        "examples": [
            "I don't think this approach works well.",
            "This feature is slow",
            "Not happy with the changes",
            "Could be better",
            "This doesn't work as expected"
        ],
        "keywords": {
            "critical_words": [
                "don't like", "not good", "problem", "issue",
                "broken", "fail", "poor", "slow", "lag",
                "bug", "error", "glitch", "bad", "worse",
                "disappointed", "annoyed", "confusing",
                "unusable", "freezing", "crashing"
            ],
            "patterns": [
                "could be better", "should be",
                "not working", "doesn't work",
                "keeps crashing", "too slow",
                "not impressed", "needs improvement",
                "having issues", "still broken"
            ]
        }
    },

    {
        "id": 5,
        "label": "Suggestion / Feedback",
        "description": "Constructive ideas or improvement recommendations.",
        "examples": [
            "It would be better with a search option.",
            "You should add dark mode",
            "I suggest adding notifications",
            "Consider adding filters",
            "It would help if..."
        ],
        "keywords": {
            "suggestion_words": [
                "should", "could", "suggest", "recommend",
                "idea", "feature", "add", "improve",
                "consider", "request", "wish",
                "allow", "enable", "support",
                "customize", "optional"
            ],
            "patterns": [
                "would be better", "better if",
                "it would help", "please add",
                "please improve", "you should add",
                "would love to see", "feature request",
                "can we have", "needs an option for",
                "it should support"
            ]
        }
    },

    {
        "id": 6,
        "label": "Neutral / Informative",
        "description": "General statements, observations, or factual comments without strong emotion.",
        "examples": [
            "The event starts at 5 PM tomorrow.",
            "Version 2.0 is out",
            "The app uses React",
            "Available on iOS and Android",
            "Posted on Instagram"
        ],
        "keywords": {
            "neutral_patterns": [
                "version", "available", "release",
                "update", "posted", "link",
                "download", "announcement",
                "official", "launch", "released",
                "published", "beta", "patch",
                "supported", "compatible"
            ],
            "patterns": [
                "now available",
                "released today",
                "rolling out",
                "available now",
                "latest version",
                "official update"
            ]
        }
    }
]

# Extract just labels for easier use
LABELS = [cat["label"] for cat in CATEGORIES]
CATEGORY_MAP = {cat["label"]: cat for cat in CATEGORIES}

def get_category_description(label: str) -> str:
    """Get description for a label (useful for ML)"""
    return CATEGORY_MAP.get(label, {}).get("description", "")

def get_category_examples(label: str) -> list:
    """Get examples for a label (useful for few-shot learning)"""
    return CATEGORY_MAP.get(label, {}).get("examples", [])