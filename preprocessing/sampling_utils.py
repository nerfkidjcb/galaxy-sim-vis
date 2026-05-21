"""Shared utility functions for sequential sampling across preprocessing."""


def sample_list(data, n):
    """Sample every nth element from a list.
    """
    if n <= 0:
        raise ValueError("N must be positive")
    return data[::n]


def sample_list_chunked(data_iterable, n):
    """Memory-efficient sampling for large datasets using chunked iteration.
    
    """
    if n <= 0:
        raise ValueError("N must be positive")
    
    index = 0
    for item in data_iterable:
        if index % n == 0:
            yield item
        index += 1

