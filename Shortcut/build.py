"""Build the generic importable workflow before signing. No PC settings are read."""
import plistlib
from pathlib import Path

def action(name, **params):
    return dict(WFWorkflowActionIdentifier="is.workflow.actions."+name,
                WFWorkflowActionParameters=params)

def variable(kind, **fields):
    return dict(WFSerializationType="WFTextTokenAttachment", Value=dict(Type=kind, **fields))

group = "412E3FA1-171A-4BB7-B41A-E894D674E638"
name_id = "2F8CF8A1-6E16-435F-A20D-A080E63A46CD"
encoded_id = "A80E84E3-2476-4577-B64F-C9197662B0FC"
item = variable("Variable", VariableName="Repeat Item")

def text_output(uuid, name):
    ref = dict(Type="ActionOutput", OutputUUID=uuid, OutputName=name)
    return dict(WFSerializationType="WFTextTokenString",
                Value=dict(string="\ufffc", attachmentsByRange={"{0, 1}": ref}))

headers = dict(WFSerializationType="WFDictionaryFieldValue",
    Value=dict(WFDictionaryFieldValueItems=[dict(WFItemType=0,
        WFKey=dict(WFSerializationType="WFTextTokenString", Value=dict(string="X-WinDrop-Name")),
        WFValue=text_output(encoded_id, "URL Encoded Text"))]))

workflow = dict(
    WFWorkflowName="Send to PC",
    WFWorkflowClientVersion="2605.0.5",
    WFWorkflowMinimumClientVersion=900,
    WFWorkflowMinimumClientVersionString="900",
    WFWorkflowIcon=dict(WFWorkflowIconStartColor=1440408063, WFWorkflowIconGlyphNumber=61440),
    WFWorkflowTypes=["ActionExtension"],
    WFWorkflowInputContentItemClasses=["WFImageContentItem"],
    WFWorkflowOutputContentItemClasses=[],
    WFWorkflowHasShortcutInputVariables=True,
    WFWorkflowImportQuestions=[dict(ActionIndex=3, Category="Parameter", ParameterKey="WFURL",
        Text="Paste your private upload link from WinDrop on your PC.", DefaultValue="")],
    WFWorkflowActions=[
        action("repeat.each", GroupingIdentifier=group, WFControlFlowMode=0,
               WFInput=variable("ExtensionInput")),
        action("getitemname", WFInput=item, UUID=name_id),
        action("urlencode", WFInput=text_output(name_id, "Name"), WFEncodeMode="Encode", UUID=encoded_id),
        action("downloadurl", WFURL="", WFHTTPHeaders=headers, WFHTTPMethod="POST", WFHTTPBodyType="File",
               WFRequestVariable=variable("Variable", VariableName="Repeat Item")),
        action("repeat.each", GroupingIdentifier=group, WFControlFlowMode=2),
    ])
Path(__file__).with_name("Send to PC.shortcut").write_bytes(plistlib.dumps(workflow, fmt=plistlib.FMT_BINARY))
