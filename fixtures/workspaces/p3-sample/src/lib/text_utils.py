"""Helpers for the release scripts."""


def title_case(text):
    """Return text with the first letter of every word in upper case."""
    return " ".join(word.capitalize() for word in text.split())


def count_words(text):
    """Return how many words text has."""
    return len(text.split())


def is_blank(text):
    return text.strip() == ""
