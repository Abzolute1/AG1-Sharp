# User guide

Tally reads one expression per line and prints the result.

    > 2 + 3
    5
    > 10 / 4
    2.5

## Operators

| Operator | Meaning        |
|----------|----------------|
| `+`      | addition       |
| `-`      | subtraction    |
| `*`      | multiplication |
| `/`      | division       |

Division by zero is an error; the program prints `error: division by zero`
and goes on with the next line.

## Greeting

Run `tally --hello Zoë` to check that the installation works. Names may contain
any letter, including accented ones such as é and ü.
