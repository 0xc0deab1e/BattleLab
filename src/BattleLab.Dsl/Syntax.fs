namespace BattleLab.Dsl

open System
open FParsec

type Diagnostic = { File: string; Line: int64; Column: int64; Stage: string; Code: string; Message: string }
type internal Node = Atom of Position * string | Form of Position * Node list

module internal Syntax =
    let private trivia = skipMany (skipAnyOf " \t\r\n" <|> (skipChar ';' >>. skipRestOfLine true))
    let private document =
        let node, nodeRef = createParserForwardedToRef<Node, unit>()
        let atom = many1Satisfy (fun c -> not (Char.IsWhiteSpace c) && c <> '(' && c <> ')' && c <> ';')
        nodeRef.Value <-
            (pipe2 getPosition (between (skipChar '(' .>> trivia) (skipChar ')') (many node)) (fun p xs -> Form(p,xs))
             <|> pipe2 getPosition atom (fun p s -> Atom(p,s))) .>> trivia

        trivia >>. many node .>> eof

    let parse file source =
        match runParserOnString document () file source with
        | Failure(message,error,_) ->
            Result.Error { File = file; Line = error.Position.Line; Column = error.Position.Column; Stage = "syntax"; Code = "dsl_syntax"; Message = message }
        | Success(nodes,_,_) -> Result.Ok nodes
